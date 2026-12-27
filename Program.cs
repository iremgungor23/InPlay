using System.Security.Claims;
using InPlay.Data;
using InPlay.Models.Entities;
using InPlay.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

// DateTime values are stored as "timestamp without time zone" (no UTC-kind checks needed)
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews(o =>
{
    // CSRF protection for every POST form (forms use asp-* tag helpers → token included automatically)
    o.Filters.Add(new Microsoft.AspNetCore.Mvc.AutoValidateAntiforgeryTokenAttribute());
});

builder.Services.Configure<InPlayOptions>(builder.Configuration.GetSection("InPlay"));

// ---------- Authentication & role based authorization (SDD 3.5)
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Account/Login";
        o.LogoutPath = "/Account/Logout";
        o.AccessDeniedPath = "/Account/AccessDenied";
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = true;
        o.Cookie.Name = "InPlay.Auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        // reject old / foreign cookies: the user must still exist in the database with the same e-mail, role and password
        // (password changed or reset → the sessions on other devices end)
        o.Events.OnValidatePrincipal = async ctx =>
        {
            var p = ctx.Principal;
            var email = p?.FindFirstValue(ClaimTypes.Email);
            var role = p?.FindFirstValue(ClaimTypes.Role);
            var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            var passwordHash = int.TryParse(p?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
                ? await db.Users.Where(u => u.UserId == id && u.Email == email && u.Role == role).Select(u => u.PasswordHash).FirstOrDefaultAsync()
                : null;
            bool valid = passwordHash != null && p?.FindFirstValue(AuthService.PasswordStampClaim) == AuthService.PasswordStamp(passwordHash);
            if (!valid)
            {
                ctx.RejectPrincipal();
                await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });
builder.Services.AddAuthorization(o =>
{
    o.AddPolicy("StudentOnly", p => p.RequireRole(Roles.Student));
    o.AddPolicy("AdminOnly", p => p.RequireRole(Roles.Admin));
});
builder.Services.AddDataProtection();

// ---------- Data Access Subsystem: EF Core + PostgreSQL (connection string: appsettings.json → ConnectionStrings:InPlayDb)
builder.Services.AddDbContext<AppDbContext>(o => o
    .UseNpgsql(builder.Configuration.GetConnectionString("InPlayDb"))
    .UseSnakeCaseNamingConvention());

// ---------- Application Subsystem modules
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
// e-mail: real SMTP when "Smtp" is configured, otherwise the development sender (code shown on the page)
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection("Smtp"));
if (builder.Configuration.GetSection("Smtp").Get<SmtpOptions>()?.IsConfigured == true)
    builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
else
    builder.Services.AddSingleton<IEmailSender, DevEmailSender>();
builder.Services.AddScoped<ActivityLogService>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<PolicyService>();
builder.Services.AddScoped<ParticipationService>();
builder.Services.AddScoped<RatingXpService>();
builder.Services.AddScoped<ClubRepService>();
builder.Services.AddScoped<ReservationService>();
builder.Services.AddScoped<FacilityTrainingService>();
builder.Services.AddScoped<ActivityService>();
builder.Services.AddScoped<RecommendationService>();
builder.Services.AddScoped<AttendanceService>();
// checks every few minutes for bookings that start within 24 hours and sends a reminder notification
builder.Services.AddHostedService<ReservationReminderService>();

var app = builder.Build();

// ---------- create the database schema (first run), required data, optional demo data
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (app.Configuration.GetValue("InPlay:UseMigrations", false)) db.Database.Migrate();   // after "dotnet ef migrations add ..."
    else db.Database.EnsureCreated();                                                       // creates all tables if the database is empty
    bool emptyDatabase = !db.Users.Any();
    EssentialData.Ensure(db, app.Configuration);                    // admin account + sport types + clubs
    if (emptyDatabase && app.Configuration.GetValue("InPlay:SeedDemoData", false))
        SeedData.Populate(db);                                       // sample students/activities (off by default)
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
