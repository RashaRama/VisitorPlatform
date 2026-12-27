using Microsoft.EntityFrameworkCore;
using QRCoder;
using ClosedXML.Excel;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<AppDbContext>(opt => opt.UseSqlite("Data Source=visitors.db"));
var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
}

app.MapGet("/", async (AppDbContext db) =>
{
    var tomorrow = DateTime.UtcNow.AddHours(3).Date.AddDays(1);
    bool isThursday = tomorrow.DayOfWeek == DayOfWeek.Thursday;
    var bookings = await db.Bookings.Where(b => b.VisitDate == tomorrow).ToListAsync();

    int remComp = 150 - bookings.Count(b => b.Department == "قسم الحاسبة");
    int remFin = 100 - bookings.Count(b => b.Department == "القسم المالي");
    int remInsp = 50 - bookings.Count(b => b.Department == "قسم التفتيش");
    var special = new[] { "المقابلات", "لجنة التعديلات", "غرفة العمليات" };
    int remSpec = 30 - bookings.Count(b => special.Contains(b.Department));

    string opts = "";
    opts += remComp > 0 ? $"<option value='قسم الحاسبة'>قسم الحاسبة (المتبقي: {remComp})</option>" : "<option disabled>قسم الحاسبة (مكتمل)</option>";
    opts += remFin > 0 ? $"<option value='القسم المالي'>القسم المالي (المتبقي: {remFin})</option>" : "<option disabled>القسم المالي (مكتمل)</option>";
    opts += remInsp > 0 ? $"<option value='قسم التفتيش'>قسم التفتيش (المتبقي: {remInsp})</option>" : "<option disabled>قسم التفتيش (مكتمل)</option>";

    if (isThursday)
        opts += remSpec > 0 ? $"<option value='المقابلات'>المقابلات - بعد الساعة 3 (المتبقي: {remSpec})</option>" : "<option disabled>المقابلات (مكتمل)</option>";
    else
        opts += remSpec > 0 ? $"<option value='لجنة التعديلات'>لجنة التعديلات (المتبقي: {remSpec})</option><option value='غرفة العمليات'>غرفة العمليات (المتبقي: {remSpec})</option>" : "<option disabled>لجنة التعديلات / العمليات (مكتمل)</option>";

    string html = $@"<!DOCTYPE html><html dir='rtl' lang='ar'><head><meta charset='UTF-8'><meta name='viewport' content='width=device-width, initial-scale=1.0'><title>حجز المراجعين</title>
    <style>body{{font-family:Tahoma;background:#f4f6f9;padding:20px}}.box{{max-width:480px;margin:auto;background:#fff;padding:25px;border-radius:10px;box-shadow:0 2px 10px rgba(0,0,0,.1)}}input,select,button{{width:100%;padding:10px;margin-top:8px;border-radius:5px;border:1px solid #ccc;box-sizing:border-box}}button{{background:#28a745;color:#fff;border:none;font-size:16px;margin-top:20px;cursor:pointer}}</style></head>
    <body><div class='box'><h2 style='text-align:center'>نظام الحجز المسبق للمراجعين</h2>
    <p style='background:#e8f4fd;padding:10px;text-align:center;border-radius:5px'>تاريخ المراجعة: <b>{tomorrow:yyyy-MM-dd}</b></p>
    <form method='post' action='/book'>
    <label>الاسم الكامل:</label><input type='text' name='FullName' required>
    <label>رقم الهاتف:</label><input type='tel' name='Phone' required>
    <label>اسم الشركة:</label><input type='text' name='CompanyName' required>
    <label>جهة المراجعة:</label><select name='Department' required><option value=''>-- اختر القسم --</option>{opts}</select>
    <button type='submit'>تأكيد الحجز وتوليد QR</button></form></div></body></html>";

    return Results.Content(html, "text/html");
});

app.MapPost("/book", async (HttpRequest req, AppDbContext db) =>
{
    var form = await req.ReadFormAsync();
    var tomorrow = DateTime.UtcNow.AddHours(3).Date.AddDays(1);
    string dept = form["Department"].ToString();
    var bookings = await db.Bookings.Where(b => b.VisitDate == tomorrow).ToListAsync();
    var special = new[] { "المقابلات", "لجنة التعديلات", "غرفة العمليات" };

    bool full = dept switch
    {
        "قسم الحاسبة" => bookings.Count(b => b.Department == "قسم الحاسبة") >= 150,
        "القسم المالي" => bookings.Count(b => b.Department == "القسم المالي") >= 100,
        "قسم التفتيش" => bookings.Count(b => b.Department == "قسم التفتيش") >= 50,
        _ when special.Contains(dept) => bookings.Count(b => special.Contains(b.Department)) >= 30,
        _ => true
    };

    if (full) return Results.Content("<h3 dir='rtl' style='color:red;text-align:center'>اكتمل العدد لهذا القسم</h3>", "text/html");

    var b = new Booking
    {
        BookingCode = Guid.NewGuid().ToString("N")[..8].ToUpper(),
        FullName = form["FullName"].ToString(),
        Phone = form["Phone"].ToString(),
        CompanyName = form["CompanyName"].ToString(),
        Department = dept,
        VisitDate = tomorrow
    };
    db.Bookings.Add(b);
    await db.SaveChangesAsync();

    using var gen = new QRCodeGenerator();
    using var data = gen.CreateQrCode($"{b.BookingCode}|{b.FullName}|{b.CompanyName}|{b.Department}|{b.VisitDate:yyyy-MM-dd}", QRCodeGenerator.ECCLevel.Q);
    using var qr = new PngByteQRCode(data);
    string img = Convert.ToBase64String(qr.GetGraphic(10));

    return Results.Content($@"<!DOCTYPE html><html dir='rtl'><head><meta charset='UTF-8'></head><body style='font-family:Tahoma;text-align:center;padding:30px'>
    <div style='max-width:400px;margin:auto;border:1px solid #ddd;padding:20px;border-radius:10px'>
    <h2 style='color:green'>تم تأكيد الحجز</h2><img src='data:image/png;base64,{img}' width='200'/><p><b>الرمز:</b> {b.BookingCode}</p>
    <p><b>الاسم:</b> {b.FullName}</p><p><b>الشركة:</b> {b.CompanyName}</p><p><b>القسم:</b> {b.Department}</p><p><b>التاريخ:</b> {b.VisitDate:yyyy-MM-dd}</p>
    <button onclick='window.print()'>طباعة التذكرة</button></div></body></html>", "text/html");
});

app.MapGet("/admin", async (HttpContext ctx, AppDbContext db) =>
{
    if (!CheckAuth(ctx)) { ctx.Response.Headers["WWW-Authenticate"] = "Basic realm=\"Admin\""; return Results.Unauthorized(); }
    var tomorrow = DateTime.UtcNow.AddHours(3).Date.AddDays(1);
    int count = await db.Bookings.CountAsync(b => b.VisitDate == tomorrow);
    return Results.Content($@"<!DOCTYPE html><html dir='rtl'><head><meta charset='UTF-8'></head><body style='font-family:Tahoma;text-align:center;padding:40px'>
    <h2>لوحة الاستعلامات</h2><p>عدد حجوزات الغد ({tomorrow:yyyy-MM-dd}): <b>{count}</b></p>
    <form action='/admin/export'><input type='date' name='date' value='{tomorrow:yyyy-MM-dd}'><br><br>
    <button type='submit' style='padding:10px 20px;background:#1d6f42;color:#fff;border:none'>تحميل ملف Excel</button></form></body></html>", "text/html");
});

app.MapGet("/admin/export", async (HttpContext ctx, AppDbContext db, DateTime? date) =>
{
    if (!CheckAuth(ctx)) { ctx.Response.Headers["WWW-Authenticate"] = "Basic realm=\"Admin\""; return Results.Unauthorized(); }
    var target = (date ?? DateTime.UtcNow.AddHours(3).Date.AddDays(1)).Date;
    var list = await db.Bookings.Where(b => b.VisitDate == target).ToListAsync();

    using var wb = new XLWorkbook();
    var ws = wb.Worksheets.Add("المراجعين");
    ws.RightToLeft = true;
    ws.Cell(1, 1).Value = "ت"; ws.Cell(1, 2).Value = "الرمز"; ws.Cell(1, 3).Value = "الاسم";
    ws.Cell(1, 4).Value = "الهاتف"; ws.Cell(1, 5).Value = "الشركة"; ws.Cell(1, 6).Value = "القسم"; ws.Cell(1, 7).Value = "التاريخ";

    for (int i = 0; i < list.Count; i++)
    {
        ws.Cell(i + 2, 1).Value = i + 1; ws.Cell(i + 2, 2).Value = list[i].BookingCode;
        ws.Cell(i + 2, 3).Value = list[i].FullName; ws.Cell(i + 2, 4).Value = list[i].Phone;
        ws.Cell(i + 2, 5).Value = list[i].CompanyName; ws.Cell(i + 2, 6).Value = list[i].Department;
        ws.Cell(i + 2, 7).Value = list[i].VisitDate.ToString("yyyy-MM-dd");
    }
    using var ms = new MemoryStream();
    wb.SaveAs(ms);
    return Results.File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Visitors_{target:yyyy-MM-dd}.xlsx");
});

app.Run();

static bool CheckAuth(HttpContext ctx)
{
    string h = ctx.Request.Headers["Authorization"].ToString();
    if (!h.StartsWith("Basic ")) return false;
    var parts = Encoding.UTF8.GetString(Convert.FromBase64String(h[6..])).Split(':');
    return parts.Length == 2 && parts[0] == "admin" && parts[1] == "Baghdad@2026";
}

public class Booking
{
    public int Id { get; set; }
    public string BookingCode { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Phone { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public string Department { get; set; } = "";
    public DateTime VisitDate { get; set; }
}

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> opt) : base(opt) { }
    public DbSet<Booking> Bookings => Set<Booking>();
}