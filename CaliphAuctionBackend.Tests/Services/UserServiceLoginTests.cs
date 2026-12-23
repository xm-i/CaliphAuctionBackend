using CaliphAuctionBackend.Data;
using CaliphAuctionBackend.Dtos.User;
using CaliphAuctionBackend.Exceptions;
using CaliphAuctionBackend.Models;
using CaliphAuctionBackend.Services.Interfaces;
using CaliphAuctionBackend.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CaliphAuctionBackend.Tests.Services;

/// <summary>
///     ログインと試行回数制限のテスト。
/// </summary>
/// <param name="fixture">データベースフィクスチャ</param>
[Collection(DatabaseCollection.Name)]
public class UserServiceLoginTests(DatabaseFixture fixture) {
	private const string Password = "correct-password";

	private readonly DatabaseFixture _fixture = fixture;
	private readonly string _ipAddress = Guid.NewGuid().ToString("N");

	/// <summary>
	///     正しいパスワードでログインでき、失敗は記録されない。
	/// </summary>
	[Fact]
	public async Task ReturnsTokenForValidPassword() {
		var user = await this._fixture.AddLoginUserAsync(Password);

		var result = await this.LoginAsync(new() { Email = user.Email, Password = Password });

		Assert.Equal(user.Id, result.User.Id);
		Assert.NotEmpty(result.AccessToken);
		Assert.Empty(await this.GetAttemptsAsync());
	}

	/// <summary>
	///     パスワードを間違えると失敗が記録される。
	/// </summary>
	[Fact]
	public async Task RecordsFailureForWrongPassword() {
		var user = await this._fixture.AddLoginUserAsync(Password);

		await Assert.ThrowsAsync<AuthenticationFailedCaliphException>(() => this.LoginAsync(new() { Email = user.Email, Password = "wrong-password" }));

		Assert.Equal(user.Email, Assert.Single(await this.GetAttemptsAsync()).Email);
	}

	/// <summary>
	///     存在しないメールアドレスでの失敗も記録される。
	/// </summary>
	[Fact]
	public async Task RecordsFailureForUnknownEmail() {
		await Assert.ThrowsAsync<AuthenticationFailedCaliphException>(() => this.LoginAsync(new() { Email = "unknown@example.com", Password = Password }));

		Assert.Equal("unknown@example.com", Assert.Single(await this.GetAttemptsAsync()).Email);
	}

	/// <summary>
	///     存在しないユーザー ID での失敗も記録される。
	/// </summary>
	[Fact]
	public async Task RecordsFailureForUnknownUserId() {
		await Assert.ThrowsAsync<AuthenticationFailedCaliphException>(() => this.LoginAsync(new() { UserId = -1, Password = Password }));

		Assert.Equal("user:-1", Assert.Single(await this.GetAttemptsAsync()).Email);
	}

	/// <summary>
	///     存在しないアカウントへの失敗が続いた IP は、正しいパスワードでもログインできなくなる。
	/// </summary>
	[Fact]
	public async Task BlocksIpAfterRepeatedUnknownAccountFailures() {
		var user = await this._fixture.AddLoginUserAsync(Password);
		for (var i = 0; i < 10; i++) {
			var email = $"unknown{i}@example.com";
			await Assert.ThrowsAsync<AuthenticationFailedCaliphException>(() => this.LoginAsync(new() { Email = email, Password = Password }));
		}

		await Assert.ThrowsAsync<IpBlockedCaliphException>(() => this.LoginAsync(new() { Email = user.Email, Password = Password }));
	}

	/// <summary>
	///     独立したスコープでログインする。
	/// </summary>
	/// <param name="loginDto">ログイン情報</param>
	/// <returns>ログイン結果</returns>
	private async Task<LoginResultDto> LoginAsync(LoginDto loginDto) {
		await using var scope = this._fixture.CreateScope();
		return await scope.ServiceProvider.GetRequiredService<IUserService>().LoginAsync(loginDto, this._ipAddress);
	}

	/// <summary>
	///     このテストの IP アドレスで記録されたログイン失敗を取得する。
	/// </summary>
	/// <returns>ログイン失敗の記録</returns>
	private async Task<List<FailedLoginAttempt>> GetAttemptsAsync() {
		await using var scope = this._fixture.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<CaliphDbContext>();
		return await db.FailedLoginAttempts.AsNoTracking().Where(x => x.IpAddress == this._ipAddress).ToListAsync(TestContext.Current.CancellationToken);
	}
}
