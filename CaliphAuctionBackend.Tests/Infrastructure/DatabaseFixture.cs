using CaliphAuctionBackend.Data;
using CaliphAuctionBackend.Models;
using CaliphAuctionBackend.Services.Implementations;
using CaliphAuctionBackend.Services.Infrastructure;
using CaliphAuctionBackend.Services.Interfaces;
using CaliphAuctionBackend.Utils;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CaliphAuctionBackend.Tests.Infrastructure;

/// <summary>
///     マイグレーション適用済みのテスト用データベースと DI コンテナを提供する。
/// </summary>
public sealed class DatabaseFixture : IAsyncLifetime {
	private const string DefaultConnectionString = "Host=localhost;Port=5432;Database=caliph_test;Username=caliph;Password=caliph";

	private const int BotUserCount = 30;
	private const string PasswordPepper = "test-pepper";

	private readonly ServiceProvider _provider;

	/// <summary>
	///     テスト用の DI コンテナを構築する。接続先は環境変数 TEST_DB_CONNECTION で変更できる。
	/// </summary>
	public DatabaseFixture() {
		var connectionString = Environment.GetEnvironmentVariable("TEST_DB_CONNECTION") ?? DefaultConnectionString;
		var configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?> {
				["Auction:MinimumEndTimeSeconds"] = MinimumEndTimeSeconds.ToString(),
				["Security:PasswordPepper"] = PasswordPepper,
				["Jwt:Key"] = "test-key-test-key-test-key-test-key-test-key",
				["Jwt:Issuer"] = "CaliphAuctionBackend.Tests",
				["Jwt:ExpireMinutes"] = "5"
			})
			.Build();

		var services = new ServiceCollection();
		services.AddSingleton<IConfiguration>(configuration);
		services.AddLogging();
		services.AddSignalR();
		services.AddHttpContextAccessor();
		services.AddDbContext<CaliphDbContext>(options => options.UseNpgsql(connectionString));
		services.AddScoped<IAuctionService, AuctionService>();
		services.AddScoped<IUserService, UserService>();
		this._provider = services.BuildServiceProvider();
	}

	/// <summary>
	///     テストで使う最低残り時間（秒）
	/// </summary>
	public static int MinimumEndTimeSeconds {
		get {
			return 30;
		}
	}

	/// <summary>
	///     テスト用データベースを作り直し、マイグレーションを適用して BOT ユーザーを登録する。
	/// </summary>
	public async ValueTask InitializeAsync() {
		await using var scope = this.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<CaliphDbContext>();
		await db.Database.EnsureDeletedAsync();
		await db.Database.MigrateAsync();

		for (var i = 0; i < BotUserCount; i++) {
			await this.AddUserAsync(true);
		}

		BotUserCache.Initialize(this._provider);
	}

	/// <summary>
	///     DI コンテナを破棄する。
	/// </summary>
	public async ValueTask DisposeAsync() {
		await this._provider.DisposeAsync();
	}

	/// <summary>
	///     DI スコープを作成する。
	/// </summary>
	/// <returns>スコープ</returns>
	public AsyncServiceScope CreateScope() {
		return this._provider.CreateAsyncScope();
	}

	/// <summary>
	///     ユーザーを作成する。残高はロットの合計になる。
	/// </summary>
	/// <param name="isBotUser">BOT ユーザーかどうか</param>
	/// <param name="lots">単価と数量の組で表すポイントロット</param>
	/// <returns>ユーザー ID</returns>
	public async Task<int> AddUserAsync(bool isBotUser = false, params (decimal UnitPrice, int Quantity)[] lots) {
		await using var scope = this.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<CaliphDbContext>();
		var key = Guid.NewGuid().ToString("N");
		var user = new User {
			Email = $"{key}@example.com",
			Username = key,
			PasswordHash = "hash",
			PasswordSalt = "salt",
			IsBotUser = isBotUser,
			PointBalance = lots.Sum(x => x.Quantity)
		};
		db.Users.Add(user);
		await db.SaveChangesAsync();

		db.PointBalanceLots.AddRange(lots.Select(x => new PointBalanceLot { UserId = user.Id, UnitPrice = x.UnitPrice, QuantityRemaining = x.Quantity }));
		await db.SaveChangesAsync();
		return user.Id;
	}

	/// <summary>
	///     ログインできるユーザーを作成する。
	/// </summary>
	/// <param name="password">パスワード</param>
	/// <returns>ユーザー ID とメールアドレス</returns>
	public async Task<(int Id, string Email)> AddLoginUserAsync(string password) {
		var userId = await this.AddUserAsync();
		await using var scope = this.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<CaliphDbContext>();
		var user = await db.Users.SingleAsync(x => x.Id == userId);
		user.PasswordSalt = SecurityUtils.GenerateSalt();
		user.PasswordHash = SecurityUtils.HashPassword(password, user.PasswordSalt, PasswordPepper);
		await db.SaveChangesAsync();
		return (user.Id, user.Email);
	}

	/// <summary>
	///     現在価格 100、入札単位 10、消費ポイント 50 のオークション商品を作成する。
	/// </summary>
	/// <param name="remaining">終了までの残り時間</param>
	/// <param name="status">状態</param>
	/// <returns>商品 ID</returns>
	public async Task<int> AddAuctionItemAsync(TimeSpan remaining, AuctionStatus status = AuctionStatus.Active) {
		await using var scope = this.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<CaliphDbContext>();
		var key = Guid.NewGuid().ToString("N");
		var item = new AuctionItem {
			Name = key,
			Description = "description",
			ThumbnailImageUrl = "/images/test.jpg",
			ImageUrl = "/images/test.jpg",
			OriginalPrice = 10000,
			StartingBid = 100,
			MinimumPrice = 10000,
			BidIncrement = 10,
			CurrentPrice = 100,
			BidPointCost = 50,
			Category = new() { Name = key, Description = "description" },
			EndTime = DateTime.UtcNow.Add(remaining),
			Status = status
		};
		db.AuctionItems.Add(item);
		await db.SaveChangesAsync();
		return item.Id;
	}
}
