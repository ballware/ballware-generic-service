using Ballware.Generic.Api;
using Ballware.Generic.Api.Endpoints;
using Ballware.Shared.Authentication;
using Ballware.Shared.Authorization;
using Ballware.Shared.Authorization.Jint;
using Ballware.Generic.Caching;
using Ballware.Generic.Data.Ef;
using Ballware.Generic.Data.Ef.Configuration;
using Ballware.Generic.Data.Ef.Postgres;
using Ballware.Generic.Data.Ef.SqlServer;
using Ballware.Generic.Jobs;
using Ballware.Generic.Mcp.Endpoints;
using Ballware.Generic.Metadata;
using Ballware.Generic.Scripting.Jint;
using Ballware.Generic.Service.Adapter;
using Ballware.Generic.Service.Configuration;
using Ballware.Generic.Service.Mappings;
using Ballware.Generic.Tenant.Data;
using Ballware.Generic.Tenant.Data.Postgres;
using Ballware.Generic.Tenant.Data.Postgres.Configuration;
using Ballware.Generic.Tenant.Data.SqlServer;
using Ballware.Generic.Tenant.Data.SqlServer.Configuration;
using Ballware.Meta.Service.Client;
using Ballware.Ml.Service.Client;
using Ballware.Shared.Mcp;
using Ballware.Shared.Mcp.Endpoints;
using Ballware.Shared.Mcp.Endpoints.Configuration;
using Ballware.Storage.Service.Client;
using Duende.AccessTokenManagement;
using Mapster;
using MapsterMapper;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Logging;
using Microsoft.OpenApi;
using Quartz;
using CorsOptions = Ballware.Generic.Service.Configuration.CorsOptions;
using SwaggerOptions = Ballware.Generic.Service.Configuration.SwaggerOptions;
using Serilog;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Ballware.Generic.Service;


public class Startup(IWebHostEnvironment environment, ConfigurationManager configuration, IServiceCollection services)
{
    private readonly string ClaimTypeScope = "scope";
    
    private IWebHostEnvironment Environment { get; } = environment;
    private ConfigurationManager Configuration { get; } = configuration;
    private IServiceCollection Services { get; } = services;

    public void InitializeServices()
    {
        CorsOptions? corsOptions = Configuration.GetSection("Cors").Get<CorsOptions>();
        AuthorizationOptions? authorizationOptions =
            Configuration.GetSection("Authorization").Get<AuthorizationOptions>();
        StorageOptions? storageOptions = Configuration.GetSection("Storage").Get<StorageOptions>();
        TenantStorageOptions? tenantStorageOptions = Configuration.GetSection("TenantStorage").Get<TenantStorageOptions>();
        PostgresTenantStorageOptions? postgresTenantStorageOptions = Configuration.GetSection("PostgresTenantStorage").Get<PostgresTenantStorageOptions>();
        SqlServerTenantStorageOptions? sqlServerTenantStorageOptions = Configuration.GetSection("SqlServerTenantStorage").Get<SqlServerTenantStorageOptions>();
        McpEndpointOptions? mcpOptions = Configuration.GetSection("Mcp").Get<McpEndpointOptions>();
        CacheOptions? cacheOptions = Configuration.GetSection("Cache").Get<CacheOptions>();
        SwaggerOptions? swaggerOptions = Configuration.GetSection("Swagger").Get<SwaggerOptions>();
        ServiceClientOptions? metaClientOptions = Configuration.GetSection("MetaClient").Get<ServiceClientOptions>();
        ServiceClientOptions? storageClientOptions = Configuration.GetSection("StorageClient").Get<ServiceClientOptions>();
        ServiceClientOptions? mlClientOptions = Configuration.GetSection("MlClient").Get<ServiceClientOptions>();
        
        Services.AddOptionsWithValidateOnStart<AuthorizationOptions>()
            .Bind(Configuration.GetSection("Authorization"))
            .ValidateDataAnnotations();
        
        Services.AddOptionsWithValidateOnStart<StorageOptions>()
            .Bind(Configuration.GetSection("Storage"))
            .ValidateDataAnnotations();        
        
        Services.AddOptionsWithValidateOnStart<TenantStorageOptions>()
            .Bind(Configuration.GetSection("TenantStorage"))
            .ValidateDataAnnotations();        
        
        Services.AddOptionsWithValidateOnStart<McpEndpointOptions>()
            .Bind(Configuration.GetSection("Mcp"))
            .ValidateDataAnnotations();
        
        Services.AddOptionsWithValidateOnStart<Ballware.Generic.Caching.Configuration.CacheOptions>()
            .Bind(Configuration.GetSection("Cache"))
            .ValidateDataAnnotations();
        
        Services.AddOptionsWithValidateOnStart<CacheOptions>()
            .Bind(Configuration.GetSection("Cache"))
            .ValidateDataAnnotations();

        Services.AddOptionsWithValidateOnStart<SwaggerOptions>()
            .Bind(Configuration.GetSection("Swagger"))
            .ValidateDataAnnotations();
        
        Services.AddOptionsWithValidateOnStart<ServiceClientOptions>()
            .Bind(Configuration.GetSection("MetaClient"))
            .ValidateDataAnnotations();
        
        Services.AddOptionsWithValidateOnStart<ServiceClientOptions>()
            .Bind(Configuration.GetSection("StorageClient"))
            .ValidateDataAnnotations();
        
        Services.AddOptionsWithValidateOnStart<ServiceClientOptions>()
            .Bind(Configuration.GetSection("MlClient"))
            .ValidateDataAnnotations();

        if (authorizationOptions == null || storageOptions == null || tenantStorageOptions == null)
        {
            throw new ConfigurationException("Required configuration for authorization and storage is missing");
        }

        var validProviders = new[] { "mssql", "postgres" };
        
        if (!validProviders.Contains(tenantStorageOptions.Provider))
        {
            throw new ConfigurationException("Invalid tenant storage provider specified. Valid providers are: " + string.Join(", ", validProviders));
        }
        
        if (mcpOptions == null)
        {
            mcpOptions = new McpEndpointOptions()
            {
                RequiredMcpScope = authorizationOptions.RequiredMetaScope,
                ResourceUri = string.Empty
            };
        }
        
        if (cacheOptions == null)
        {
            cacheOptions = new CacheOptions();
        }

        if (metaClientOptions == null)
        {
            throw new ConfigurationException("Required configuration for metaClient is missing");
        }

        if (storageClientOptions == null)
        {
            throw new ConfigurationException("Required configuration for storageClient is missing");
        }
        
        if (mlClientOptions == null)
        {
            throw new ConfigurationException("Required configuration for mlClient is missing");
        }

        Services.AddMemoryCache();
        
        if (!string.IsNullOrEmpty(cacheOptions.RedisConfiguration))
        {
            Services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = cacheOptions.RedisConfiguration;
                options.InstanceName = cacheOptions.RedisInstanceName;
            });
        }
        else
        {
            Services.AddDistributedMemoryCache();
        }

        Services.AddBallwareGenericDistributedCaching();

        Services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        }).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.Authority = authorizationOptions.Authority;
            options.Audience = authorizationOptions.Audience;
            options.RequireHttpsMetadata = authorizationOptions.RequireHttpsMetadata;
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    var authorizationHeader = context.Request.Headers.Authorization.ToString();

                    if (authorizationHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    {
                        var token = authorizationHeader["Bearer ".Length..].Trim();

                        if (!string.IsNullOrEmpty(token))
                        {
                            context.Token = token;
                        }
                    }

                    return Task.CompletedTask;
                }
            }.AttachUserInfoEnrichment();
            options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters()
            {
                ValidIssuer = authorizationOptions.Issuer ?? authorizationOptions.Authority
            };
        });

        Services.AddAuthorizationBuilder()
            .AddPolicy("genericApi", policy => policy.RequireAssertion(context =>
                context.User
                    .Claims
                    .Where(c => ClaimTypeScope == c.Type)
                    .SelectMany(c => c.Value.Split(' '))
                    .Any(s => s.Equals(authorizationOptions.RequiredMetaScope, StringComparison.Ordinal)))
            )
            .AddPolicy("metaApi", policy => policy.RequireAssertion(context =>
                    context.User
                        .Claims
                        .Where(c => ClaimTypeScope == c.Type)
                        .SelectMany(c => c.Value.Split(' '))
                        .Any(s => s.Equals(authorizationOptions.RequiredMetaScope, StringComparison.Ordinal)))
            )
            .AddPolicy("serviceApi", policy => policy.RequireAssertion(context =>
                context.User
                    .Claims
                    .Where(c => ClaimTypeScope == c.Type)
                    .SelectMany(c => c.Value.Split(' '))
                    .Any(s => s.Equals(authorizationOptions.RequiredServiceScope, StringComparison.Ordinal)))
            )
            .AddPolicy("schemaApi", policy => policy.RequireAssertion(context =>
                context.User
                    .Claims
                    .Where(c => ClaimTypeScope == c.Type)
                    .SelectMany(c => c.Value.Split(' '))
                    .Any(s => s.Equals(authorizationOptions.RequiredSchemaScope, StringComparison.Ordinal)))
            );

        if (corsOptions != null)
        {
            Services.AddCors(options =>
            {
                options.AddDefaultPolicy(c =>
                {
                    c.WithOrigins(corsOptions.AllowedOrigins)
                        .WithMethods(corsOptions.AllowedMethods)
                        .WithHeaders(corsOptions.AllowedHeaders);
                });
            });
        }
        
        Services.Configure<JsonOptions>(options =>
        {
            options.JsonSerializerOptions.PropertyNamingPolicy = null;
        });
        
        Services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = null;
        });
        
        Services.AddHttpContextAccessor();

        Services.AddMvcCore()
            .AddApiExplorer();

        Services.AddControllers();
        
        Services.Configure<QuartzOptions>(Configuration.GetSection("Quartz"));
        Services.AddBallwareGenericBackgroundJobs();

        Services.AddClientCredentialsTokenManagement()
            .AddClient("meta", client =>
            {
                client.TokenEndpoint = new Uri(metaClientOptions.TokenEndpoint);

                client.ClientId = ClientId.Parse(metaClientOptions.ClientId);
                client.ClientSecret = ClientSecret.Parse(metaClientOptions.ClientSecret);

                client.Scope = Duende.AccessTokenManagement.Scope.Parse(metaClientOptions.Scopes);
            })
            .AddClient("storage", client =>
            {
                client.TokenEndpoint = new Uri(storageClientOptions.TokenEndpoint);

                client.ClientId = ClientId.Parse(storageClientOptions.ClientId);
                client.ClientSecret = ClientSecret.Parse(storageClientOptions.ClientSecret);

                client.Scope = Duende.AccessTokenManagement.Scope.Parse(storageClientOptions.Scopes);
            })
            .AddClient("ml", client =>
            {
                client.TokenEndpoint = new Uri(mlClientOptions.TokenEndpoint);

                client.ClientId = ClientId.Parse(mlClientOptions.ClientId);
                client.ClientSecret = ClientSecret.Parse(mlClientOptions.ClientSecret);

                client.Scope = Duende.AccessTokenManagement.Scope.Parse(mlClientOptions.Scopes);
            });
        
        Services.AddHttpClient<MetaServiceClient>(client =>
            {
                client.BaseAddress = new Uri(metaClientOptions.ServiceUrl);
            })
#if DEBUG            
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler()
            {
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            })
#endif                  
            .AddClientCredentialsTokenHandler(ClientCredentialsClientName.Parse("meta"));

        Services.AddHttpClient<StorageServiceClient>(client =>
            {
                client.BaseAddress = new Uri(storageClientOptions.ServiceUrl);
            })
#if DEBUG            
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler()
            {
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            })
#endif            
            .AddClientCredentialsTokenHandler(ClientCredentialsClientName.Parse("storage"));
        
        Services.AddHttpClient<MlServiceClient>(client =>
            {
                client.BaseAddress = new Uri(mlClientOptions.ServiceUrl);
            })
#if DEBUG            
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler()
            {
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            })
#endif                        
            .AddClientCredentialsTokenHandler(ClientCredentialsClientName.Parse("ml"));
        
        Services.Configure<UserInfoEnrichmentOptions>(options =>
        {
            options.Authority ??= authorizationOptions.Authority;
            options.Issuer ??= authorizationOptions.Issuer;
        });
        
        Services.AddBallwareSharedUserInfoEnrichment(Configuration);
        
#if DEBUG
        Services.AddHttpClient(UserInfoEnricher.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false,
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            });
#endif
        
        var mapsterConfig = new TypeAdapterConfig()
            .AddBallwareTenantStorageMappings();
        
        new MetaServiceGenericMetadataProfile().Register(mapsterConfig);
        
        Services.AddSingleton(mapsterConfig);
        Services.AddScoped<IMapper, ServiceMapper>();
        
        Services.AddScoped<IMetadataAdapter, MetaServiceMetadataAdapter>();
        Services.AddScoped<IMlAdapter, MlServiceMlAdapter>();
        Services.AddScoped<IGenericFileStorageAdapter, StorageServiceFileStorageAdapter>();
        Services.AddScoped<IJobsFileStorageAdapter, StorageServiceFileStorageAdapter>();
        
        Services.AddBallwareSharedAuthorizationUtils(authorizationOptions.TenantClaim, authorizationOptions.UserIdClaim, authorizationOptions.RightClaim);
        Services.AddBallwareSharedJintRightsChecker();
        Services.AddBallwareJintGenericScripting();

        var tenantMasterConnectionStringIdentifier = tenantStorageOptions.ConnectionString;
            
        if (string.IsNullOrWhiteSpace(tenantMasterConnectionStringIdentifier))
        {
            throw new ConfigurationException("Tenant master connection string is not configured");
        }
            
        var tenantMasterConnectionString = Configuration.GetConnectionString(tenantMasterConnectionStringIdentifier);
            
        if (string.IsNullOrWhiteSpace(tenantMasterConnectionString))
        {
            throw new ConfigurationException("Tenant master connection string is not found in configuration");
        }
        
        if ("mssql".Equals(tenantStorageOptions.Provider, StringComparison.InvariantCultureIgnoreCase))
        {
            Services.AddBallwareTenantStorageForSqlServer(storageOptions, tenantMasterConnectionString);    
        } 
        else if ("postgres".Equals(tenantStorageOptions.Provider, StringComparison.InvariantCultureIgnoreCase))
        {
            Services.AddBallwareTenantStorageForPostgres(storageOptions, tenantMasterConnectionString);
        }
        
        Services.AddBallwareTenantGenericStorage(builder =>
        {
            if (sqlServerTenantStorageOptions != null && sqlServerTenantStorageOptions.Enabled)
            {
                var sqlServerTenantConnectionStringIdentifier = sqlServerTenantStorageOptions.ConnectionString;
            
                if (string.IsNullOrWhiteSpace(sqlServerTenantConnectionStringIdentifier))
                {
                    throw new ConfigurationException("SQL Server tenant connection string is not configured");
                }
            
                var sqlServerTenantConnectionString = Configuration.GetConnectionString(sqlServerTenantConnectionStringIdentifier);
            
                if (string.IsNullOrWhiteSpace(sqlServerTenantConnectionString))
                {
                    throw new ConfigurationException("SQL Server tenant connection string is not found in configuration");
                }
                
                builder.AddSqlServerTenantDataStorage(sqlServerTenantConnectionString, sqlServerTenantStorageOptions);
            }
            
            if (postgresTenantStorageOptions != null && postgresTenantStorageOptions.Enabled)
            {
                var postgresTenantConnectionStringIdentifier = postgresTenantStorageOptions.ConnectionString;
            
                if (string.IsNullOrWhiteSpace(postgresTenantConnectionStringIdentifier))
                {
                    throw new ConfigurationException("Postgres tenant connection string is not configured");
                }
            
                var postgresTenantConnectionString = Configuration.GetConnectionString(postgresTenantConnectionStringIdentifier);
            
                if (string.IsNullOrWhiteSpace(postgresTenantConnectionString))
                {
                    throw new ConfigurationException("Postgres tenant connection string is not found in configuration");
                }
                
                builder.AddPostgresTenantDataStorage(postgresTenantConnectionString, postgresTenantStorageOptions);
            }
        });

        Services.AddBallwareMcpTools((serviceProvider, registry) =>
        {
            registry.RegisterBallwareGenericTools();
        });
        
        Services.AddBallwareMcpEndpoint(mcpOptions);
        
        Services.AddEndpointsApiExplorer();
        
        if (swaggerOptions != null)
        {
            Services.AddSwaggerGen(c =>
            {
                c.SwaggerDoc("generic", new Microsoft.OpenApi.OpenApiInfo
                {
                    Title = "ballware Generic API",
                    Version = "v1"
                });
                
                c.SwaggerDoc("service", new Microsoft.OpenApi.OpenApiInfo
                {
                    Title = "ballware Service API",
                    Version = "v1"
                });
                
                c.SwaggerDoc("schema", new Microsoft.OpenApi.OpenApiInfo
                {
                    Title = "ballware Schema API",
                    Version = "v1"
                });
                
                c.SwaggerDoc("meta", new Microsoft.OpenApi.OpenApiInfo
                {
                    Title = "ballware Generic Meta API",
                    Version = "v1"
                });

                c.EnableAnnotations();

                c.AddSecurityDefinition("oidc", new OpenApiSecurityScheme
                {
                    Type = Microsoft.OpenApi.SecuritySchemeType.OpenIdConnect,
                    OpenIdConnectUrl = new Uri(authorizationOptions.Authority + "/.well-known/openid-configuration")
                });

                c.AddOperationFilterInstance(new GroupScopeSecurityFilter(authorizationOptions!));
            });
        }
    }

    public void InitializeApp(WebApplication app)
    {
        if (Environment.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
            IdentityModelEventSource.ShowPII = true;
        }
        
        app.UseExceptionHandler(errorApp =>
        {
            errorApp.Run(async context =>
            {
                var exceptionFeature = context.Features.Get<IExceptionHandlerPathFeature>();
                var exception = exceptionFeature?.Error;

                if (exception != null)
                {
                    Log.Error(exception, "Unhandled exception occurred");

                    var problemDetails = new ProblemDetails
                    {
                        Type = "https://httpstatuses.com/500",
                        Title = "An unexpected error occurred.",
                        Status = StatusCodes.Status500InternalServerError,
                        Detail = app.Environment.IsDevelopment() ? exception.ToString() : null,
                        Instance = context.Request.Path
                    };

                    context.Response.StatusCode = problemDetails.Status.Value;
                    context.Response.ContentType = "application/problem+json";
                    await context.Response.WriteAsJsonAsync(problemDetails);
                }
            });
        });

        app.UseCors();
        app.UseRouting();

        app.UseAuthorization();

        app.MapLookupUserDataApi("/tenant/lookup");
        app.MapLookupServiceDataApi("/tenant/lookup");
        app.MapMlModelDataApi("/tenant/mlmodel");
        app.MapProcessingStateDataApi("/tenant/processingstate");
        app.MapStatisticDataApi("/tenant/statistic");
        app.MapTenantServiceDataApi("/tenant/tenant");
        app.MapGenericDataApi("/generic");
        
        app.MapTenantServiceSchemaApi("/tenant/tenant");
        
        var mcpEndpointOptions = app.Services.GetService<IOptions<McpEndpointOptions>>()?.Value;
        
        var authorizationOptions = app.Services.GetRequiredService<IOptions<AuthorizationOptions>>().Value;
        var swaggerOptions = app.Services.GetService<IOptions<SwaggerOptions>>()?.Value;

        if (mcpEndpointOptions != null && mcpEndpointOptions.Enabled)
        {
            var logger = app.Services.GetService<ILogger<Startup>>();
            
            logger?.LogDebug("Enabling MCP endpoint at /generic/mcp");
            app.UseBallwareMcpOAuthProtectedResource(mcpEndpointOptions, authorizationOptions.Issuer ?? authorizationOptions.Authority);
            app.MapBallwareUserMcpEndpoint("/generic/mcp", mcpEndpointOptions);
        }
        
        if (swaggerOptions != null)
        {
            app.MapSwagger("generic/swagger/{documentName}/swagger.{extension}");

            app.UseSwagger(c =>
            {
                c.RouteTemplate = "generic/swagger/{documentName}/swagger.{extension}";
            });

            if (swaggerOptions.EnableClient)
            {
                app.UseSwaggerUI(c =>
                {
                    c.RoutePrefix = "generic/swagger";
                    c.SwaggerEndpoint("generic/swagger.json", "ballware Generic API");
                    c.SwaggerEndpoint("service/swagger.json", "ballware Service API");
                    c.SwaggerEndpoint("schema/swagger.json", "ballware Schema API");
                    c.SwaggerEndpoint("meta/swagger.json", "ballware Generic Meta API");

                    c.OAuthClientId(swaggerOptions.ClientId);
                    c.OAuthClientSecret(swaggerOptions.ClientSecret);
                    c.OAuthScopes(RequiredUiScopes(swaggerOptions, authorizationOptions).ToArray());
                    c.OAuthUsePkce();
                });
            }
        }
    }

    private static IEnumerable<string> RequiredUiScopes(SwaggerOptions swaggerOptions, AuthorizationOptions authorizationOptions)
    {
        var scopes = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var scope in (swaggerOptions.RequiredScopes ?? string.Empty).Split(" ", StringSplitOptions.RemoveEmptyEntries))
        {
            if (seen.Add(scope))
            {
                scopes.Add(scope);
            }
        }

        foreach (var scope in new[]
                 {
                     authorizationOptions.RequiredMetaScope,
                     authorizationOptions.RequiredServiceScope,
                     authorizationOptions.RequiredSchemaScope
                 })
        {
            if (seen.Add(scope))
            {
                scopes.Add(scope);
            }
        }

        return scopes;
    }
}

/// <summary>
/// Declares the OpenIdConnect security requirement per operation, derived from the authorization
/// policy of the API explorer group the operation belongs to, instead of one global requirement.
/// </summary>
public class GroupScopeSecurityFilter(AuthorizationOptions authorizationOptions) : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var requiredScope = context.ApiDescription.GroupName switch
        {
            "service" => authorizationOptions.RequiredServiceScope,
            "schema" => authorizationOptions.RequiredSchemaScope,
            _ => authorizationOptions.RequiredMetaScope
        };

        operation.Security =
        [
            new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecuritySchemeReference("oidc", context.Document),
                    new List<string> { "openid", requiredScope }
                }
            }
        ];
    }
}
