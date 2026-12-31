using RikiPath.Infrastructure.Options;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Npgsql;
using RikiPath.WebApi.Infrastructure;
using RikiPath.WebApi.Swagger;
using RikiPath.Application;
using RikiPath.Application.Handlers;
using RikiPath.Application.Hubs;
using RikiPath.Application.IClients;
using RikiPath.Application.IRepositories;
using RikiPath.Application.IServices;
using RikiPath.Application.Options;
using RikiPath.Domain;
using RikiPath.Infrastructure;
using RikiPath.Infrastructure.Clients;
using RikiPath.Infrastructure.Services;
using RikiPath.WebApi.Hubs;
using RikiPath.WebApi.Middleware;
using RikiPath.WebApi.Services;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Reflection;
using System.Text;
using System.Text.Json.Serialization;

internal class Program
{
    private static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", Microsoft.Extensions.Logging.LogLevel.Warning);
        builder.WebHost.ConfigureKestrel(server =>
        {
            server.AddServerHeader = false;
            server.Limits.MaxRequestBodySize = 30 * 1024 * 1024;
        });
        builder.Services.Configure<FormOptions>(options =>
        {
            options.MultipartBodyLengthLimit = 30 * 1024 * 1024;
        });
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        });

        // 1. Bind AppSettings
        var configuration = builder.Configuration;
        var appSettings = configuration.GetSection("AppSettings").Get<AppSettings>()
                          ?? configuration.Get<AppSettings>()
                          ?? new AppSettings();

        builder.Services.Configure<AppSettings>(configuration.GetSection("AppSettings"));

        var payOsSection = configuration.GetSection("AppSettings:PayOs");
        if (!payOsSection.Exists()) payOsSection = configuration.GetSection("PayOsSettings");
        if (!payOsSection.Exists()) payOsSection = configuration.GetSection("PayOs");
        appSettings.PayOs = payOsSection.Get<PayOsSettings>() ?? appSettings.PayOs ?? new PayOsSettings();
        appSettings.GoogleAuth = configuration.GetSection("GoogleAuth").Get<GoogleAuthSettings>()
                                ?? appSettings.GoogleAuth;
        configuration.GetSection("AwsAudio").Bind(appSettings.AwsAudio);
        RikiPath.Application.Helpers.AllowedMediaUrlPolicy.ConfigureApprovedAudioBaseUrl(appSettings.AwsAudio.PublicBaseUrl);
        builder.Services.AddSingleton(appSettings);
        var disableQaBackgroundWorkers = configuration.GetValue<bool>("LocalQaVerification:DisableBackgroundWorkers");
        if (disableQaBackgroundWorkers && !builder.Environment.IsEnvironment("MentorQA"))
            throw new InvalidOperationException("Background workers may only be disabled for isolated MentorQA verification.");

        // The transcription worker is event-driven and waits without polling when no
        // upload/retry has requested an AWS transcription.
        builder.Services.AddSingleton<ContentAudioTranscriptionWakeup>();

        builder.Services.Configure<PayOsSettings>(payOsSection);
        builder.Services.Configure<AiSettings>(configuration.GetSection("Ai"));
        builder.Services.AddOptions<AmazonTranscribeSettings>()
            .Bind(configuration.GetSection("AmazonTranscribe"))
            .Validate(settings => settings.Language == "ja-JP" && settings.SampleRate == 16000,
                "RikiPath Amazon Transcribe requires ja-JP and 16000 Hz PCM.")
            .Validate(settings => settings.SessionUrlLifetimeSeconds is >= 15 and <= 300,
                "Amazon Transcribe session URL lifetime must be 15–300 seconds.");
        builder.Services.AddHttpClient("TranscribeAudioDownload")
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        builder.Services.AddHttpClient("TranscribeTranscriptDownload");
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("auth-sensitive", context =>
                System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                    _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 20,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }));
            options.AddPolicy("speech-session", context =>
                System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                    context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                    _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }));
            options.AddPolicy("mentor-availability-submit", context =>
                System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                    context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                    _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 20,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }));
            options.AddPolicy("dictionary-translate", context =>
                System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                    context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                    _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 30,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }));
            options.AddPolicy("mentor-ai-content", context =>
                System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                    context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                    _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromHours(1),
                        QueueLimit = 0,
                    }));
        });
        builder.Services.AddOptions<MentorSlotGenerationOptions>()
            .Bind(configuration.GetSection(MentorSlotGenerationOptions.SectionName))
            .Validate(options =>
            {
                try
                {
                    _ = options.ToPolicy();
                    return true;
                }
                catch (ArgumentException)
                {
                    return false;
                }
                catch (TimeZoneNotFoundException)
                {
                    return false;
                }
            }, "Cấu hình tạo khung giờ hỗ trợ Mentor không hợp lệ.")
            .ValidateOnStart();

        // 2. Database Context - Npgsql using ConnectionStrings:DefaultConnection + Slow query telemetry
        builder.Services.AddSingleton<SlowDbCommandInterceptor>();
        builder.Services.AddScoped<DatabaseSchemaReadinessService>();
        builder.Services.AddDbContext<AppDbContext>((serviceProvider, options) =>
        {
            var connection = appSettings?.ConnectionStrings?.DefaultConnection
                             ?? builder.Configuration.GetConnectionString("DefaultConnection");

            if (string.IsNullOrWhiteSpace(connection))
            {
                if (!EF.IsDesignTime)
                    throw new InvalidOperationException("Database connection string not configured. Please set ConnectionStrings:DefaultConnection.");

                connection = "Host=rikipath-design-only.invalid;Database=rikipath_design_only";
            }

            var npgsqlConnection = new NpgsqlConnectionStringBuilder(connection);
            // Keep pooled PostgreSQL sessions active so managed databases do not close them
            // while they are idle and hand a dead session back to the next request/worker.
            if (npgsqlConnection.KeepAlive == 0)
                npgsqlConnection.KeepAlive = 5;

            options.UseNpgsql(npgsqlConnection.ConnectionString, npgOptions =>
            {
                npgOptions.EnableRetryOnFailure();
            });

            options.AddInterceptors(serviceProvider.GetRequiredService<SlowDbCommandInterceptor>());
            options.ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.MultipleCollectionIncludeWarning));
        });

        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

        // 3. Infrastructure & Helpers
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddHttpClient();
        builder.Services.AddHttpClient<RikiPath.Application.Services.SupabaseFileStorageService>(c =>
            c.Timeout = TimeSpan.FromMinutes(10));
        var calendarProtection = builder.Services.AddDataProtection().SetApplicationName("RikiPath.MentorCalendar");
        var calendarKeysPath = builder.Configuration["GoogleCalendar:DataProtectionKeysPath"]
            ?? builder.Configuration["AiConfiguration:DataProtectionKeysPath"];
        if (!string.IsNullOrWhiteSpace(calendarKeysPath)) calendarProtection.PersistKeysToFileSystem(new DirectoryInfo(calendarKeysPath));
        builder.Services.AddHttpClient("MentorCalendar", c => c.Timeout = TimeSpan.FromSeconds(15));
        builder.Services.AddScoped<IMentorCalendarService, MentorCalendarService>();
        if (!disableQaBackgroundWorkers)
            builder.Services.AddHostedService<MentorCalendarWorker>();
        builder.Services.AddHttpClient<IJlptExamSource, RikiPath.Infrastructure.Services.JlptExamSource>(c => c.Timeout = TimeSpan.FromSeconds(15));
        if (!disableQaBackgroundWorkers)
        {
            builder.Services.AddHostedService<ContentAudioTranscriptionWorker>();
            builder.Services.AddHostedService<RikiPath.Infrastructure.Services.SrsReminderWorker>();
            builder.Services.AddHostedService<RikiPath.Infrastructure.Services.MockTestNotificationReconciliationWorker>();
            builder.Services.AddHostedService<RikiPath.Infrastructure.Services.StudyCohortLifecycleWorker>();
        }
        builder.Services.Configure<ContentSeedSnapshotOptions>(
            builder.Configuration.GetSection(ContentSeedSnapshotOptions.SectionName));
        builder.Services.AddScoped<IContentSeedSnapshotService, ContentSeedSnapshotService>();
        builder.Services.AddScoped<SpeakingWritingCurriculumSeeder>();
        builder.Services.AddScoped<FullMockExamSeeder>();
        builder.Services.AddScoped<KanjiMultiLevelVocabularySeeder>();
        builder.Services.AddScoped<KankenJsstPlacementSeeder>();
        builder.Services.AddScoped<KankenJsstCurriculumSeeder>();
        builder.Services.AddMemoryCache();

        // 3b. Firebase Admin SDK — dùng để verify idToken do React (Firebase Phone Auth) gửi lên.
        // File service-account.json tải từ Firebase Console > Project Settings > Service Accounts,
        // KHÔNG commit vào git (đặt path trong appsettings.json: "Firebase:ServiceAccountPath").
        //var firebaseCredentialPath = configuration["Firebase:ServiceAccountPath"];
        //if (string.IsNullOrWhiteSpace(firebaseCredentialPath))
        //{
        //    throw new InvalidOperationException("Thiếu cấu hình Firebase:ServiceAccountPath trong appsettings.");
        //}

        // Guard tránh init 2 lần (vd. khi hot-reload) — FirebaseApp.Create ném exception nếu đã có DefaultInstance.
        //if (FirebaseApp.DefaultInstance == null)
        //{
        //    FirebaseApp.Create(new AppOptions
        //    {
        //        Credential = GoogleCredential.FromFile(firebaseCredentialPath),
        //    });
        //}

        // Helper: kiểm tra 1 class có implement 1 interface không, hỗ trợ cả open generic
        // interface (vd IGenericRepository<T>) vốn không hoạt động đúng với IsAssignableFrom thông thường.
        static bool ImplementsInterface(Type type, Type iface)
        {
            if (!iface.IsGenericTypeDefinition)
            {
                return iface.IsAssignableFrom(type);
            }

            // iface là open generic (IGenericRepository<>) -> so sánh qua GetGenericTypeDefinition()
            if (type.IsGenericTypeDefinition)
            {
                if (type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == iface))
                    return true;

                var baseType = type.BaseType;
                while (baseType != null)
                {
                    if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == iface)
                        return true;
                    baseType = baseType.BaseType;
                }
            }

            return false;
        }

        // 4. Repository & Unit of Work Registration
        builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

        var repoInterfaceAssembly = typeof(IUserAccountRepository).Assembly;
        var repoImplAssembly = typeof(UnitOfWork).Assembly;

        var repoInterfaces = repoInterfaceAssembly.GetTypes()
            .Where(t => t.IsInterface && t.Namespace != null && t.Namespace.EndsWith(".IRepositories"));

        var repoImplementations = repoImplAssembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract)
            .ToList();

        foreach (var iface in repoInterfaces)
        {
            // Quy ước đặt tên: IXxxRepository -> XxxRepository
            var expectedName = iface.Name.TrimStart('I');
            var candidates = repoImplementations
                .Where(t => ImplementsInterface(t, iface))
                .ToList();

            var impl = candidates.FirstOrDefault(t => t.Name == expectedName)
                       ?? (candidates.Count == 1 ? candidates[0] : null);

            if (impl == null)
            {
                if (candidates.Count > 1)
                    throw new InvalidOperationException(
                        $"Nhiều class implement {iface.FullName} nhưng không có class nào tên '{expectedName}'. " +
                        $"Ứng viên: {string.Join(", ", candidates.Select(c => c.Name))}. Đổi tên class hoặc đăng ký thủ công.");

                throw new InvalidOperationException($"Không tìm thấy implementation cho {iface.FullName} trong {repoImplAssembly.GetName().Name}.");
            }

            builder.Services.AddScoped(iface, impl);
        }

        // 5. Service Registration (Quét cả Application và Infrastructure để tự động nhận IFileStorageService,
        //    IAiUsageQuotaService, IFirebaseAuthService,...)
        var applicationAssembly = typeof(ILessonProgressService).Assembly; // RikiPath.Application
        var infrastructureAssembly = typeof(UnitOfWork).Assembly;           // RikiPath.Infrastructure

        var serviceInterfaces = applicationAssembly.GetTypes()
            .Where(t => t.IsInterface && t.Namespace != null && t.Namespace.EndsWith(".IServices"));

        var allImplementations = applicationAssembly.GetTypes()
            .Concat(infrastructureAssembly.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract)
            .ToList();

        foreach (var iface in serviceInterfaces)
        {
            var expectedName = iface.Name.TrimStart('I');
            var candidates = allImplementations
                .Where(t => ImplementsInterface(t, iface))
                .ToList();

            var impl = candidates.FirstOrDefault(t => t.Name == expectedName)
                       ?? (candidates.Count == 1 ? candidates[0] : null);

            if (impl == null)
            {
                if (candidates.Count > 1)
                    throw new InvalidOperationException(
                        $"Nhiều class implement {iface.FullName} nhưng không có class nào tên '{expectedName}'. " +
                        $"Ứng viên: {string.Join(", ", candidates.Select(c => c.Name))}. Đổi tên class hoặc đăng ký thủ công.");

                throw new InvalidOperationException(
                    $"Không tìm thấy implementation cho {iface.FullName} trong {applicationAssembly.GetName().Name} hoặc {infrastructureAssembly.GetName().Name}.");
            }

            builder.Services.AddScoped(iface, impl);
        }

        // Chỉ môi trường QA cô lập được thay storage; môi trường thường dùng router AWS audio / Supabase tài liệu.
        if (configuration.GetValue<bool>("LocalQaVerificationStorage:Enabled"))
        {
            if (!builder.Environment.IsEnvironment("MentorQA"))
                throw new InvalidOperationException("Local QA verification storage chỉ được bật trong MentorQA.");
            builder.Services.AddScoped<IFileStorageService, LocalQaFileStorageService>();
        }
        else if ((builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("MentorQA")) &&
            configuration.GetValue<bool>("LocalDevMediaStorage:Enabled"))
        {
            builder.Services.AddScoped<IFileStorageService, LocalDevMediaStorageService>();
        }

        var manuallyRegisteredClientInterfaces = new[] { typeof(IPaymentGatewayClient), typeof(IAiLearningPathClient), typeof(IAiGradingClient), typeof(IAiOcrClient), typeof(IAiContentAuthoringClient), typeof(IAiEssayGradingClient), typeof(IAiContentReviewClient), typeof(IAiTranslationClient), typeof(ISpeechRecognitionClient) };

        if (Type.GetType("RikiPath.Infrastructure.Clients.PayOsClient, RikiPath.Infrastructure") != null)
        {
            builder.Services.AddHttpClient<IPaymentGatewayClient, PayOsClient>(client =>
            {
                if (!string.IsNullOrEmpty(builder.Configuration["PayOs:BaseUrl"]))
                    client.BaseAddress = new Uri(builder.Configuration["PayOs:BaseUrl"]);
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            });
        }

        builder.Services.AddOpenAiFeatures(configuration);
        builder.Services.AddScoped<RikiPath.Application.Services.SubscriptionAccessService>();
        // Process-local record of each learner's running AI learning-path generation (real stages only).
        builder.Services.AddSingleton<RikiPath.Application.Services.LearningPathGenerationTracker>();
        builder.Services.AddScoped<RikiPath.Application.Services.AdaptiveSkillProfileService>();
        builder.Services.AddScoped<RikiPath.Application.Services.MockTestExplanationService>();
        builder.Services.AddScoped<RikiPath.Application.Services.ManualContentService>();
        builder.Services.AddScoped<RikiPath.Application.Services.AdminLearningContentService>();
        builder.Services.AddScoped<RikiPath.WebApi.Services.ZipExcelImportService>();
        builder.Services.AddScoped<RikiPath.Application.Services.ZipExcelReviewService>();
        builder.Services.AddScoped<RikiPath.WebApi.Services.MentorAiClassContentService>();
        builder.Services.AddScoped<RikiPath.Application.Services.HomeworkService>();

        builder.Services.AddScoped<LearnerFeedbackService>();
        if (builder.Environment.IsEnvironment("M4E2E"))
        {
            // End-to-end fixtures must not call an external AI provider.
            builder.Services.AddSingleton<IAiLearningPathClient, M4E2eAiLearningPathClient>();
        }

        var clientInterfaces = applicationAssembly.GetTypes()
            .Where(t => t.IsInterface && t.Namespace != null && t.Namespace.EndsWith(".IClients"))
            .Where(t => !manuallyRegisteredClientInterfaces.Contains(t));

        foreach (var iface in clientInterfaces)
        {
            var expectedName = iface.Name.TrimStart('I');
            var candidates = allImplementations
                .Where(t => ImplementsInterface(t, iface))
                .ToList();

            var impl = candidates.FirstOrDefault(t => t.Name == expectedName)
                       ?? (candidates.Count == 1 ? candidates[0] : null);

            if (impl == null)
            {
                if (candidates.Count > 1)
                    throw new InvalidOperationException(
                        $"Nhiều class implement {iface.FullName} nhưng không có class nào tên '{expectedName}'. " +
                        $"Ứng viên: {string.Join(", ", candidates.Select(c => c.Name))}. Đổi tên class hoặc đăng ký thủ công.");

                Console.WriteLine(
                    $"[WARN] Chưa có implementation cho {iface.FullName} - bỏ qua đăng ký DI. " +
                    $"Service nào inject interface này sẽ lỗi lúc chạy tới khi bạn thêm class '{expectedName}' implement nó.");
                continue;
            }

            builder.Services.AddScoped(iface, impl);
        }

        // 6c. SignalR: the legacy Consultant signaling remains separate from the Mentor meeting hub.
        builder.Services.AddSignalR(o => o.EnableDetailedErrors = builder.Environment.IsDevelopment());
        builder.Services.AddSingleton<ICallConnectionTracker, CallConnectionTracker>();
        builder.Services.AddSingleton<HandwritingSyncSessionStore>();

        builder.Services.AddScoped<ISheetImportHandler, KanjiImportHandler>();
        builder.Services.AddScoped<ISheetImportHandler, VocabularyImportHandler>();
        builder.Services.AddScoped<ISheetImportHandler, GrammarImportHandler>();
        builder.Services.AddScoped<ISheetImportHandler, LessonImportHandler>();
        builder.Services.AddScoped<ISheetImportHandler, MockTestImportHandler>();
        builder.Services.AddScoped<ISheetImportHandler, PracticeExerciseImportHandler>();
        if (!disableQaBackgroundWorkers)
            builder.Services.AddHostedService<MentorOutboxDispatcherService>();
        builder.Services.AddScoped<MentorOutboxDispatcherService>();
        builder.Services.Configure<FcmOptions>(builder.Configuration.GetSection("Fcm"));
        builder.Services.AddHttpClient<IFcmTransport, DefaultFcmTransport>();
        builder.Services.AddScoped<IFcmPushService, FcmPushService>();
        // 7. JWT Authentication & Authorization
        // AuthService phát JWT từ AppSettings.SecretToken; không chấp nhận cấu hình
        // dự phòng mà dịch vụ đăng nhập không đọc được (sẽ gây HTTP 500 sau startup).
        var secret = appSettings?.SecretToken?.Value;
        byte[] keyBytes;
        if (string.IsNullOrWhiteSpace(secret))
        {
            if (!EF.IsDesignTime)
                throw new InvalidOperationException("AppSettings:SecretToken:Value is not configured. Configure JWT secret in appsettings.");

            // Ephemeral design-time bytes only for EF CLI metadata discovery; runtime startup always rejects missing JWT secrets.
            keyBytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        }
        else
        {
            keyBytes = Encoding.UTF8.GetBytes(secret);
        }

        var key = new SymmetricSecurityKey(keyBytes);

        builder.Services
            .AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                options.RequireHttpsMetadata = true;
                options.SaveToken = true;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = key,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromMinutes(2),
                    ValidateIssuer = false,
                    ValidateAudience = false
                };

                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var rawId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                        var jwtRole = context.Principal?.FindFirstValue(ClaimTypes.Role);
                        if (!int.TryParse(rawId, out var userId) || string.IsNullOrWhiteSpace(jwtRole))
                        {
                            context.Fail("Phiên đăng nhập không hợp lệ.");
                            return;
                        }

                        var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                        var user = await db.Users.AsNoTracking()
                            .Where(account => account.Id == userId)
                            .Select(account => new { account.Role, account.IsDeleted, account.TokenVersion })
                            .SingleOrDefaultAsync(context.HttpContext.RequestAborted);
                        if (user is null || user.IsDeleted || !string.Equals(user.Role.ToString(), jwtRole, StringComparison.Ordinal))
                        {
                            context.Fail("Quyền tài khoản đã thay đổi. Vui lòng đăng nhập lại.");
                            return;
                        }
                        if (!int.TryParse(context.Principal?.FindFirstValue("tv"), out var tv) || tv != user.TokenVersion)
                            context.Fail("Phiên đăng nhập đã hết hiệu lực. Vui lòng đăng nhập lại.");
                    },
                    OnMessageReceived = context =>
                    {
                        var accessToken = context.Request.Query["access_token"].FirstOrDefault();
                        if (!string.IsNullOrEmpty(accessToken) &&
                            (context.HttpContext.Request.Path.StartsWithSegments("/hubs/consultation-call")
                             || context.HttpContext.Request.Path.StartsWithSegments("/hubs/mentor-meeting")
                             || context.HttpContext.Request.Path.StartsWithSegments("/hubs/notification")
                             || context.HttpContext.Request.Path.StartsWithSegments("/hubs/handwriting-sync")))
                        {
                            context.Token = accessToken;
                        }

                        return Task.CompletedTask;
                    }
                };
            });

        builder.Services.AddAuthorization();
        builder.Services.AddExceptionHandler<GlobalApiExceptionHandler>();
        builder.Services.AddProblemDetails();

        // 8. Controllers & JSON Formatting
        builder.Services.AddControllers()
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
                options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            });

        // 9. Swagger / OpenAPI - with JWT security
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(c =>
        {
            var xmlFiles = new[]
            {
                $"{Assembly.GetExecutingAssembly().GetName().Name}.xml",
                "RikiPath.Application.xml"
            };
            foreach (var file in xmlFiles)
            {
                var xmlPath = Path.Combine(AppContext.BaseDirectory, file);
                if (File.Exists(xmlPath))
                {
                    c.IncludeXmlComments(xmlPath, includeControllerXmlComments: true);
                }
            }
            c.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "RikiPath API",
                Version = "v1",
                Description = "API RikiPath sử dụng các đường dẫn nghiệp vụ chuẩn, không gắn phiên bản."
            });
            c.DocumentFilter<CanonicalApiDocumentFilter>();
            c.OperationFilter<CanonicalApiOperationFilter>();

            var securityScheme = new OpenApiSecurityScheme
            {
                Name = "Authorization",
                Description = "Nhập JWT Bearer theo định dạng: Bearer {token}.",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            };

            c.AddSecurityDefinition("Bearer", securityScheme);

            c.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
        {
            securityScheme,
            Array.Empty<string>()
        }
            });
        });

        // CORS
        var isDevCors = builder.Environment.IsDevelopment();
        builder.Services.AddCors(options =>
        {
            options.AddPolicy("DefaultCorsPolicy", policy =>
            {
                if (isDevCors)
                {
                    policy.SetIsOriginAllowed(origin =>
                    {
                        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
                        if (string.Equals(origin, "https://riki-path-web.vercel.app", StringComparison.OrdinalIgnoreCase))
                            return true;
                        if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                            || uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                            || uri.Host.EndsWith(".ngrok-free.dev", StringComparison.OrdinalIgnoreCase)
                            || uri.Host.EndsWith(".ngrok-free.app", StringComparison.OrdinalIgnoreCase)
                            || uri.Host.EndsWith(".ngrok.app", StringComparison.OrdinalIgnoreCase)
                            || uri.Host.EndsWith(".trycloudflare.com", StringComparison.OrdinalIgnoreCase)
                            || uri.Host.EndsWith(".lhr.life", StringComparison.OrdinalIgnoreCase)
                            || uri.Host.EndsWith(".loca.lt", StringComparison.OrdinalIgnoreCase))
                            return true;
                        // Allow local LAN IPv4 addresses during Development so phones on the same Wi-Fi can connect.
                        if (System.Net.IPAddress.TryParse(uri.Host, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        {
                            var b = ip.GetAddressBytes();
                            return b[0] == 10
                                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                                || (b[0] == 192 && b[1] == 168);
                        }
                        return false;
                    })
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials()
                    .WithExposedHeaders("Content-Disposition", "X-Snapshot-Total-Tables", "X-Snapshot-Total-Rows");
                }
                else
                {
                    policy.WithOrigins("http://localhost:5173", "https://riki-path-web.vercel.app", "https://rikipath.app.edu.vn")
                          .AllowAnyHeader()
                          .AllowAnyMethod()
                          .AllowCredentials() // Bắt buộc phải có để SignalR hoạt động
                          .WithExposedHeaders("Content-Disposition", "X-Snapshot-Total-Tables", "X-Snapshot-Total-Rows");
                }
            });
        });
        var app = builder.Build();

        if (app.Environment.IsEnvironment("M4E2E"))
        {
            // The deterministic stub writes real learning-path rows into whatever database this process
            // is connected to; make that impossible to miss so stub plans never reach a shared database.
            app.Logger.LogWarning(
                "M4E2E environment: AI learning paths come from the deterministic test stub, not a real AI model. " +
                "Every generated path is test data; run this environment only against a disposable database.");
        }

        // 10. Middleware Pipeline
        app.UseForwardedHeaders();
        app.UseMiddleware<RequestObservabilityAndSecurityMiddleware>();
        // API errors have the same safe, correlated response in every environment.
        // DeveloperExceptionPage can include request headers and credentials in ProblemDetails.
        app.UseExceptionHandler();
        if (!app.Environment.IsDevelopment()) app.UseHsts();
        app.UseSwagger();
        app.UseSwaggerUI(c =>
        {
            c.DocumentTitle = "RikiPath API Swagger";
            c.SwaggerEndpoint("/swagger/v1/swagger.json", "RikiPath API v1");
        });

        app.UseHttpsRedirection();
        app.UseCors("DefaultCorsPolicy");
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();

        // Liveness probe: checks process responsiveness only (never queries DB, avoids restart loops).
        app.MapGet("/health/live", () => Results.Ok(new
        {
            status = "Live",
            service = "RikiPath.WebApi",
            timestampUtc = DateTime.UtcNow,
        })).AllowAnonymous();

        // Readiness probe: verifies PostgreSQL connectivity and critical schema/migration parity (read-only).
        app.MapGet("/health/ready", async (DatabaseSchemaReadinessService readiness, CancellationToken ct) =>
        {
            var result = await readiness.CheckAsync(ct);
            return result.IsReady
                ? Results.Ok(new { status = result.Status, reason = result.Reason, timestampUtc = DateTime.UtcNow })
                : Results.Json(
                    new
                    {
                        status = result.Status,
                        reason = result.Reason,
                        missingRequiredTables = result.MissingRequiredTables,
                        pendingMigrationCount = result.PendingMigrationCount,
                        timestampUtc = DateTime.UtcNow,
                    },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
        }).AllowAnonymous();

        app.MapControllers();

        app.MapHub<MentorMeetingHub>("/hubs/mentor-meeting");
        app.MapHub<NotificationHub>("/hubs/notification");
        app.MapHub<HandwritingSyncHub>("/hubs/handwriting-sync");

        await ApplyContentSeedSnapshotOnStartupAsync(app);
        await SeedSpeakingWritingCurriculumOnStartupAsync(app);
        await SeedFullMockExamsOnStartupAsync(app);
        await SeedKanjiMultiLevelVocabulariesOnStartupAsync(app);
        await SeedKankenJsstPlacementOnStartupAsync(app);
        await SeedKankenJsstCurriculumOnStartupAsync(app);

        await app.RunAsync();
    }

    private static async Task SeedSpeakingWritingCurriculumOnStartupAsync(WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
            return;

        try
        {
            using var scope = app.Services.CreateScope();
            var seeder = scope.ServiceProvider.GetRequiredService<SpeakingWritingCurriculumSeeder>();
            await seeder.SeedAsync(app.Lifetime.ApplicationStopping);
        }
        catch (OperationCanceledException)
        {
            // Server đang dừng trong quá trình khởi động.
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "Không thể tự động seed dữ liệu bài học Speaking & Writing khi khởi động server.");
        }
    }

    private static async Task SeedFullMockExamsOnStartupAsync(WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
            return;

        try
        {
            using var scope = app.Services.CreateScope();
            var seeder = scope.ServiceProvider.GetRequiredService<FullMockExamSeeder>();
            await seeder.SeedAsync(app.Lifetime.ApplicationStopping);
        }
        catch (OperationCanceledException)
        {
            // Server đang dừng trong quá trình khởi động.
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "Không thể tự động seed dữ liệu đề thi thử JLPT (FullMockTest) khi khởi động server.");
        }
    }

    private static async Task SeedKanjiMultiLevelVocabulariesOnStartupAsync(WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
            return;

        try
        {
            using var scope = app.Services.CreateScope();
            var seeder = scope.ServiceProvider.GetRequiredService<KanjiMultiLevelVocabularySeeder>();
            await seeder.SeedAsync(app.Lifetime.ApplicationStopping);
        }
        catch (OperationCanceledException)
        {
            // Server đang dừng trong quá trình khởi động.
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "Không thể tự động đồng bộ dữ liệu Kanji đa cấp độ và từ vựng theo cấp độ khi khởi động server.");
        }
    }

    private static async Task SeedKankenJsstPlacementOnStartupAsync(WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
            return;

        try
        {
            using var scope = app.Services.CreateScope();
            var seeder = scope.ServiceProvider.GetRequiredService<KankenJsstPlacementSeeder>();
            await seeder.SeedAsync(app.Lifetime.ApplicationStopping);
        }
        catch (OperationCanceledException)
        {
            // Server đang dừng trong quá trình khởi động.
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "Không thể tự động seed dữ liệu đánh giá năng lực Kanken & JSST khi khởi động server.");
        }
    }

    private static async Task SeedKankenJsstCurriculumOnStartupAsync(WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
            return;

        try
        {
            using var scope = app.Services.CreateScope();
            var seeder = scope.ServiceProvider.GetRequiredService<KankenJsstCurriculumSeeder>();
            await seeder.SeedAsync(app.Lifetime.ApplicationStopping);
        }
        catch (OperationCanceledException)
        {
            // Server đang dừng trong quá trình khởi động.
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "Không thể tự động seed bộ bài học lộ trình Kanken & JSST khi khởi động server.");
        }
    }

    private static async Task ApplyContentSeedSnapshotOnStartupAsync(WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
            return;

        var snapshotOptions = app.Configuration
            .GetSection(ContentSeedSnapshotOptions.SectionName)
            .Get<ContentSeedSnapshotOptions>() ?? new ContentSeedSnapshotOptions();
        if (!snapshotOptions.Enabled || !snapshotOptions.RunOnStartup)
            return;

        try
        {
            using var scope = app.Services.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IContentSeedSnapshotService>();
            await service.ApplySnapshotFileAsync(null, app.Lifetime.ApplicationStopping);
        }
        catch (OperationCanceledException)
        {
            // Server đang dừng trong quá trình khởi động.
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "Không thể tự động nạp file ContentSeedSnapshot khi khởi động server.");
        }
    }
}
