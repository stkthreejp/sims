using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using SIMS.Application.DTOs.Auth;
using SIMS.Application.Interfaces.Services;
using SIMS.Application.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;
using SIMS.Infrastructure.Data;
using Xunit;

namespace SIMS.Application.Tests.Services;

// A page reload has no access token, so the app calls /auth/refresh with the cookie
// from sign-in. Each call below runs in its own DI scope, like a separate HTTP request.
public class AuthServiceRefreshTokenTests
{
    private const string Password = "P@ssword123!";

    [Fact]
    public async Task RefreshAfterLogin_RestoresTheSession_AndKeepsRotating()
    {
        await using var fixture = await AuthFixture.CreateAsync();

        var login = await fixture.RunAsync(auth => auth.LoginAsync(new LoginRequestDto { UserName = "jane", Password = Password }, "1.1.1.1"));
        Assert.True(login.IsSuccess, login.ErrorMessage);

        var first = await fixture.RunAsync(auth => auth.RefreshTokenAsync(login.Value!.RefreshToken!, "1.1.1.1"));
        Assert.True(first.IsSuccess, $"{first.ErrorCode}: {first.ErrorMessage}");

        var second = await fixture.RunAsync(auth => auth.RefreshTokenAsync(first.Value!.RefreshToken!, "1.1.1.1"));
        Assert.True(second.IsSuccess, $"{second.ErrorCode}: {second.ErrorMessage}");
    }

    [Fact]
    public async Task RefreshWithAnAlreadyRotatedToken_IsRejectedAsReuse()
    {
        await using var fixture = await AuthFixture.CreateAsync();

        var login = await fixture.RunAsync(auth => auth.LoginAsync(new LoginRequestDto { UserName = "jane", Password = Password }, "1.1.1.1"));
        var rotated = await fixture.RunAsync(auth => auth.RefreshTokenAsync(login.Value!.RefreshToken!, "1.1.1.1"));
        Assert.True(rotated.IsSuccess, $"{rotated.ErrorCode}: {rotated.ErrorMessage}");

        var replay = await fixture.RunAsync(auth => auth.RefreshTokenAsync(login.Value!.RefreshToken!, "1.1.1.1"));
        Assert.Equal("TOKEN_REUSE_DETECTED", replay.ErrorCode);
    }

    private sealed class AuthFixture : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;

        private AuthFixture(ServiceProvider provider) => _provider = provider;

        public static async Task<AuthFixture> CreateAsync()
        {
            var dbName = Guid.NewGuid().ToString();
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "test-signing-key-that-is-at-least-32-bytes-long",
                ["Jwt:Issuer"] = "sims-tests",
                ["Jwt:Audience"] = "sims-tests",
            }).Build();

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IConfiguration>(config);
            services.AddDbContext<ApplicationDbContext>(options => options.UseInMemoryDatabase(dbName));
            services.AddScoped<DbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());
            services.AddIdentity<User, Role>().AddEntityFrameworkStores<ApplicationDbContext>().AddDefaultTokenProviders();
            services.AddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(
                new StaticConfigurationManager<OpenIdConnectConfiguration>(new OpenIdConnectConfiguration()));
            services.AddScoped<IAuthService, AuthService>();

            var provider = services.BuildServiceProvider();
            using (var scope = provider.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreatedAsync();
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
                var created = await userManager.CreateAsync(new User
                {
                    UserName = "jane",
                    Email = "jane@example.com",
                    FirstName = "Jane",
                    LastName = "Doe",
                    Status = UserStatus.Active,
                }, Password);
                Assert.True(created.Succeeded, string.Join(", ", created.Errors.Select(e => e.Description)));
            }

            return new AuthFixture(provider);
        }

        public async Task<T> RunAsync<T>(Func<IAuthService, Task<T>> call)
        {
            using var scope = _provider.CreateScope();
            return await call(scope.ServiceProvider.GetRequiredService<IAuthService>());
        }

        public ValueTask DisposeAsync() => _provider.DisposeAsync();
    }
}
