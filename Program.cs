using CIVS.Data;
using CIVS.Middleware;
using Microsoft.AspNetCore.DataProtection;
using CIVS.Services.Fel;
using CIVS.Services.Implementations;
using CIVS.Services.Interfaces;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// La cadena de conexion NO vive en appsettings.json: trae credenciales.
//   Desarrollo -> User Secrets   (dotnet user-secrets set "ConnectionStrings:DefaultConnection" "...")
//   Servidor   -> variable de entorno ConnectionStrings__DefaultConnection
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Falta la cadena de conexion 'DefaultConnection'. " +
        "En desarrollo configurala con: " +
        "dotnet user-secrets set \"ConnectionStrings:DefaultConnection\" \"Server=...;Database=CIVS;...\" " +
        "En un servidor, definila en la variable de entorno ConnectionStrings__DefaultConnection.");
}

builder.Services.AddControllersWithViews(options =>
{
    // Mensajes en español para los errores del enlazador de modelos. Sin esto,
    // un campo numérico vacío responde "The value '' is invalid."
    var mensajes = options.ModelBindingMessageProvider;

    mensajes.SetValueMustNotBeNullAccessor(
        _ => "Este campo es obligatorio.");
    mensajes.SetMissingBindRequiredValueAccessor(
        campo => $"Falta el campo '{campo}'.");
    mensajes.SetMissingKeyOrValueAccessor(
        () => "Este campo es obligatorio.");
    mensajes.SetAttemptedValueIsInvalidAccessor(
        (valor, campo) => $"'{valor}' no es un valor válido para {campo}.");
    mensajes.SetUnknownValueIsInvalidAccessor(
        campo => $"El valor indicado para {campo} no es válido.");
    mensajes.SetValueIsInvalidAccessor(
        valor => $"'{valor}' no es un valor válido.");
    mensajes.SetNonPropertyAttemptedValueIsInvalidAccessor(
        valor => $"'{valor}' no es un valor válido.");
    mensajes.SetNonPropertyUnknownValueIsInvalidAccessor(
        () => "El valor indicado no es válido.");
    mensajes.SetNonPropertyValueMustBeANumberAccessor(
        () => "Debe ingresar un número.");
    mensajes.SetValueMustBeANumberAccessor(
        campo => $"{campo} debe ser un número.");
});

builder.Services.AddSingleton<IPasswordService, PasswordService>();
builder.Services.AddScoped<ICobroService, CobroService>();
builder.Services.AddScoped<IFolioService, FolioService>();
builder.Services.AddSingleton<IRelojClinica, RelojClinica>();
builder.Services.AddScoped<IAuditoriaService, AuditoriaService>();
builder.Services.AddScoped<IFacturacionService, FacturacionService>();
builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();

// ── Facturación electrónica (régimen FEL de la SAT) ──────────────────────────
// Los datos del emisor van en appsettings; las credenciales del certificador NO
// (Fel__Certificador__Usuario, Fel__Certificador__Llave).
builder.Services.Configure<OpcionesFel>(
    builder.Configuration.GetSection(OpcionesFel.Seccion));

builder.Services.AddScoped<IGeneradorXmlDte, GeneradorXmlDte>();
builder.Services.AddScoped<IFelService, FelService>();

// El certificador se elige al arrancar y no por petición: así una instalación
// mal configurada falla al iniciar y no a mitad de un cobro.
var modoFel = builder.Configuration.GetValue<ModoFel>($"{OpcionesFel.Seccion}:Modo");

if (modoFel == ModoFel.Infile)
{
    builder.Services.AddHttpClient<ICertificadorDte, CertificadorInfile>();
}
else
{
    builder.Services.AddScoped<ICertificadorDte, CertificadorSimulado>();
}

// Datos del servidor de correo. Las credenciales NO van en appsettings:
// se configuran con User Secrets o variables de entorno, igual que la
// cadena de conexión (Correo__Usuario, Correo__Password).
builder.Services.Configure<OpcionesCorreo>(
    builder.Configuration.GetSection(OpcionesCorreo.Seccion));

// AuditoriaService necesita el usuario de la petición en curso.
builder.Services.AddHttpContextAccessor();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(
        connectionString,
        sqlOptions =>
        {
            sqlOptions.EnableRetryOnFailure(
                maxRetryCount: 5,
                maxRetryDelay: TimeSpan.FromSeconds(10),
                errorNumbersToAdd: null
            );
        }
    ));

// Limite de peticiones al login, por direccion IP. Frena la fuerza bruta
// distribuida entre varias cuentas, que el bloqueo por usuario no detiene.
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("login", contexto =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: contexto.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(5),
                QueueLimit = 0
            }));

    options.OnRejected = async (contexto, cancellationToken) =>
    {
        contexto.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

        contexto.HttpContext.Response.Redirect(
            "/Auth/Login?demasiadosIntentos=1");

        await Task.CompletedTask;
    };
});

// Las llaves que firman las cookies se guardan en disco. Sin esto, cada
// reinicio genera llaves nuevas y todas las sesiones abiertas se caen.
var rutaLlaves = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys");
Directory.CreateDirectory(rutaLlaves);

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(rutaLlaves))
    .SetApplicationName("CIVS");

builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = "CIVS.Antiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
});

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Auth/Login";
        options.LogoutPath = "/Auth/Logout";
        options.AccessDeniedPath = "/Auth/AccesoDenegado";

        options.Cookie.Name = "CIVS.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.IsEssential = true;

        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
    });

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// Las cabeceras van antes que nada, para que apliquen también a los
// archivos estáticos y a las páginas de error.
app.UseSecurityHeaders();

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseRateLimiter();

app.UseAuthentication();

// Valida contra la base que la sesión de la cookie siga vigente, para poder
// revocar accesos de inmediato. Va después de UseAuthentication (necesita el
// usuario ya resuelto) y antes de UseAuthorization.
app.UseSessionTokenValidation();

app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();