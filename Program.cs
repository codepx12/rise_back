using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Rise.API.Data;
using Rise.API.Services;
using Rise.API.Utils;
using Rise.API.Hubs;
using DotNetEnv;

// Charger les variables d'environnement depuis le fichier .env (uniquement en développement)
if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") == "Development")
{
    try
    {
        Env.Load();
        Console.WriteLine("✅ Fichier .env chargé");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"⚠️ Fichier .env non trouvé: {ex.Message}");
    }
}
else
{
    Console.WriteLine("ℹ️ Production mode - utilisation des variables d'environnement système");
}

var builder = WebApplication.CreateBuilder(args);

// Add services to the container
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Construire la chaîne de connexion à partir des variables d'environnement
var dbHost = Environment.GetEnvironmentVariable("DB_HOST") ?? "localhost";
var dbPort = Environment.GetEnvironmentVariable("DB_PORT") ?? "5432";
var dbName = Environment.GetEnvironmentVariable("DB_NAME") ?? "rise_db";
var dbUser = Environment.GetEnvironmentVariable("DB_USER") ?? "postgres";
var dbPassword = Environment.GetEnvironmentVariable("DB_PASSWORD") ?? "postgres";

// Configuration de la chaîne de connexion avec options optimisées pour Render
var connectionString = $"Host={dbHost};Port={dbPort};Database={dbName};Username={dbUser};Password={dbPassword};SSL Mode=Require;Trust Server Certificate=true;Timeout=60;Command Timeout=60;Keepalive=30;";

Console.WriteLine($"🔌 Connexion à la base de données: {dbHost}:{dbPort}/{dbName}");

// Add DbContext avec options de retry pour gérer les problèmes de connexion
builder.Services.AddDbContext<RiseDbContext>(options =>
{
    options.UseNpgsql(connectionString, npgsqlOptions =>
    {
        npgsqlOptions.EnableRetryOnFailure(
            maxRetryCount: 5,
            maxRetryDelay: TimeSpan.FromSeconds(10),
            errorCodesToAdd: null
        );
        npgsqlOptions.CommandTimeout(60);
    });
});

// Add Authentication avec variables d'environnement
var jwtSecretKey = Environment.GetEnvironmentVariable("JWT_SECRET_KEY") 
    ?? "your-super-secret-key-change-this-in-production-at-least-32-characters-long";
var jwtIssuer = Environment.GetEnvironmentVariable("JWT_ISSUER") ?? "rise-api";
var jwtAudience = Environment.GetEnvironmentVariable("JWT_AUDIENCE") ?? "rise-app";

var key = Encoding.UTF8.GetBytes(jwtSecretKey);

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(key),
        ValidateIssuer = true,
        ValidIssuer = jwtIssuer,
        ValidateAudience = true,
        ValidAudience = jwtAudience,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.Zero
    };
    
    // Support pour les tokens JWT en query string (pour SignalR/WebSocket)
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            
            // Si c'est une demande WebSocket/SignalR et qu'il y a un token en query
            if (!string.IsNullOrEmpty(accessToken) &&
                (context.Request.Path.StartsWithSegments("/messageHub") ||
                 context.Request.Path.StartsWithSegments("/postHub")))
            {
                context.Token = accessToken;
            }
            
            return Task.CompletedTask;
        }
    };
});

// Add Authorization
builder.Services.AddAuthorization();

// Add CORS avec variables d'environnement
var allowedOriginsString = Environment.GetEnvironmentVariable("ALLOWED_ORIGINS") 
    ?? "http://localhost:5173";
var allowedOrigins = allowedOriginsString.Split(',', StringSplitOptions.RemoveEmptyEntries);

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowConfiguredOrigins", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyMethod()
              .AllowAnyHeader()
              .AllowCredentials();
    });
});

// Register Services
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IEventService, EventService>();
builder.Services.AddScoped<IPollService, PollService>();
builder.Services.AddScoped<IVoteService, VoteService>();
builder.Services.AddScoped<IPostService, PostService>();
builder.Services.AddScoped<IMessageService, MessageService>();
builder.Services.AddScoped<IFormService, FormService>();
builder.Services.AddScoped<IFormAnalyticsService, FormAnalyticsService>();

// Add SignalR
builder.Services.AddSignalR();

// Add Controllers with JSON serializer configuration
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.DictionaryKeyPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    });

var app = builder.Build();

// Configure to listen on all interfaces (0.0.0.0) for network access
app.Urls.Clear();
app.Urls.Add("http://0.0.0.0:5000");

// Configure the HTTP request pipeline
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Initialize admin user on startup with error handling
try
{
    using (var scope = app.Services.CreateScope())
    {
        var dbContext = scope.ServiceProvider.GetRequiredService<RiseDbContext>();
        
        // Vérifier la connexion à la base de données
        Console.WriteLine("🔍 Vérification de la connexion à la base de données...");
        var canConnect = dbContext.Database.CanConnect();
        
        if (canConnect)
        {
            Console.WriteLine("✅ Connexion à la base de données réussie!");
            
            // Appliquer les migrations automatiquement
            Console.WriteLine("🔄 Application des migrations...");
            dbContext.Database.Migrate();
            Console.WriteLine("✅ Migrations appliquées avec succès!");
            
            // Initialiser les données de démarrage
            SeedData.InitializeAdminUser(dbContext);
            Console.WriteLine("✅ Utilisateur admin initialisé!");
        }
        else
        {
            Console.WriteLine("❌ Impossible de se connecter à la base de données!");
        }
    }
}
catch (Exception ex)
{
    Console.WriteLine($"⚠️ Erreur lors de l'initialisation de la base de données: {ex.Message}");
    Console.WriteLine($"📋 Détails: {ex.InnerException?.Message ?? ex.StackTrace}");
    // Continue anyway - the app can still run without seed data
}

// Use CORS before authentication
app.UseCors("AllowConfiguredOrigins");

// Servir les fichiers statiques (images, CSS, etc.)
app.UseStaticFiles();

// Only use HTTPS redirection in production
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// Map SignalR Hubs
app.MapHub<PostHub>("/postHub");
app.MapHub<MessageHub>("/messageHub");

Console.WriteLine("🚀 Application démarrée avec succès!");
Console.WriteLine($"📡 Écoute sur: http://0.0.0.0:5000");

app.Run();