using CaliphAuctionBackend.Data;
using CaliphAuctionBackend.Exceptions;
using CaliphAuctionBackend.Models;
using CaliphAuctionBackend.Services.Interfaces;
using CaliphAuctionBackend.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CaliphAuctionBackend.Tests.Services;

/// <summary>
///     入札とポイント消費のテスト。
/// </summary>
/// <param name="fixture">データベースフィクスチャ</param>
[Collection(DatabaseCollection.Name)]
public class AuctionServicePlaceBidTests(DatabaseFixture fixture) {
	private readonly DatabaseFixture _fixture = fixture;

	/// <summary>
	///     入札に成功すると、価格・最高入札者・入札履歴・ポイント残高が更新される。
	/// </summary>
	[Fact]
	public async Task UpdatesItemAndConsumesPoints() {
		var userId = await this._fixture.AddUserAsync(lots: (1m, 200));
		var itemId = await this._fixture.AddAuctionItemAsync(TimeSpan.FromHours(1));

		await this.PlaceBidAsync(userId, itemId, 110);

		var item = await this.GetItemAsync(itemId);
		Assert.Equal(110, item.CurrentPrice);
		Assert.Equal(userId, item.CurrentHighestBidUserId);
		Assert.Equal(50, item.TotalBidCost);
		var bid = Assert.Single(item.Bids);
		Assert.Equal((userId, 110L), (bid.UserId, bid.BidAmount));
		Assert.Equal(150, await this.GetBalanceAsync(userId));

		var transaction = Assert.Single(await this.GetTransactionsAsync(userId));
		Assert.Equal(PointTransactionType.Spend, transaction.Type);
		Assert.Equal(-50, transaction.TotalAmount);
		Assert.Equal(150, transaction.BalanceAfter);
		Assert.Equal(bid.Id, transaction.BidId);
	}

	/// <summary>
	///     ポイントは単価の安いロットから消費され、利用金額には消費したロットの単価が反映される。
	/// </summary>
	[Fact]
	public async Task ConsumesCheapestLotsFirst() {
		var userId = await this._fixture.AddUserAsync(lots: [(1m, 100), (0m, 30)]);
		var itemId = await this._fixture.AddAuctionItemAsync(TimeSpan.FromHours(1));

		await this.PlaceBidAsync(userId, itemId, 110);

		var lots = await this.GetLotsAsync(userId);
		Assert.Equal([(0m, 0), (1m, 80)], lots.Select(x => (x.UnitPrice, x.QuantityRemaining)));
		Assert.Equal(20, (await this.GetItemAsync(itemId)).TotalBidCost);
		var transaction = Assert.Single(await this.GetTransactionsAsync(userId));
		Assert.Equal([-30, -20], transaction.Entries.OrderBy(x => x.UnitPrice).Select(x => x.Quantity));
	}

	/// <summary>
	///     BOT の入札ではポイントを消費せず、利用金額も積み上げない。
	/// </summary>
	[Fact]
	public async Task DoesNotChargeBotUsers() {
		var botUserId = await this._fixture.AddUserAsync(true);
		var itemId = await this._fixture.AddAuctionItemAsync(TimeSpan.FromHours(1));

		await this.PlaceBidAsync(botUserId, itemId, 110);

		var item = await this.GetItemAsync(itemId);
		Assert.Equal(botUserId, item.CurrentHighestBidUserId);
		Assert.Equal(0, item.TotalBidCost);
		Assert.Empty(await this.GetTransactionsAsync(botUserId));
	}

	/// <summary>
	///     次の入札金額と一致しない入札は拒否され、ポイントは減らない。
	/// </summary>
	/// <param name="amount">入札金額</param>
	[Theory]
	[InlineData(100)]
	[InlineData(109)]
	[InlineData(120)]
	public async Task RejectsUnexpectedAmount(long amount) {
		var userId = await this._fixture.AddUserAsync(lots: (1m, 200));
		var itemId = await this._fixture.AddAuctionItemAsync(TimeSpan.FromHours(1));

		await Assert.ThrowsAsync<ValidationCaliphException>(() => this.PlaceBidAsync(userId, itemId, amount));

		await this.AssertNoBidAsync(userId, itemId, 200);
	}

	/// <summary>
	///     残高が足りない入札は拒否され、価格は変わらない。
	/// </summary>
	[Fact]
	public async Task RejectsInsufficientPoints() {
		var userId = await this._fixture.AddUserAsync(lots: (1m, 49));
		var itemId = await this._fixture.AddAuctionItemAsync(TimeSpan.FromHours(1));

		await Assert.ThrowsAsync<ValidationCaliphException>(() => this.PlaceBidAsync(userId, itemId, 110));

		await this.AssertNoBidAsync(userId, itemId, 49);
	}

	/// <summary>
	///     すでに最高入札者であるユーザーの入札は拒否される。
	/// </summary>
	[Fact]
	public async Task RejectsCurrentHighestBidder() {
		var userId = await this._fixture.AddUserAsync(lots: (1m, 200));
		var itemId = await this._fixture.AddAuctionItemAsync(TimeSpan.FromHours(1));
		await this.PlaceBidAsync(userId, itemId, 110);

		await Assert.ThrowsAsync<ValidationCaliphException>(() => this.PlaceBidAsync(userId, itemId, 120));

		Assert.Equal(110, (await this.GetItemAsync(itemId)).CurrentPrice);
		Assert.Equal(150, await this.GetBalanceAsync(userId));
	}

	/// <summary>
	///     開催中でない商品への入札は拒否される。
	/// </summary>
	/// <param name="status">商品の状態</param>
	[Theory]
	[InlineData(AuctionStatus.Preparing)]
	[InlineData(AuctionStatus.Ended)]
	public async Task RejectsInactiveItem(AuctionStatus status) {
		var userId = await this._fixture.AddUserAsync(lots: (1m, 200));
		var itemId = await this._fixture.AddAuctionItemAsync(TimeSpan.FromHours(1), status);

		await Assert.ThrowsAsync<ValidationCaliphException>(() => this.PlaceBidAsync(userId, itemId, 110));

		await this.AssertNoBidAsync(userId, itemId, 200);
	}

	/// <summary>
	///     状態が開催中のままでも、終了時刻を過ぎた商品へのユーザーの入札は拒否される。
	/// </summary>
	/// <param name="secondsSinceEnd">終了してからの秒数</param>
	[Theory]
	[InlineData(1)]
	[InlineData(600)]
	public async Task RejectsUserBidAfterEndTime(int secondsSinceEnd) {
		var userId = await this._fixture.AddUserAsync(lots: (1m, 200));
		var itemId = await this._fixture.AddAuctionItemAsync(TimeSpan.FromSeconds(-secondsSinceEnd));

		await Assert.ThrowsAsync<ValidationCaliphException>(() => this.PlaceBidAsync(userId, itemId, 110));

		await this.AssertNoBidAsync(userId, itemId, 200);
	}

	/// <summary>
	///     終了時刻を過ぎた商品に BOT が入札すると、終了時刻が最低残り時間まで延長される。
	/// </summary>
	[Fact]
	public async Task BotBidRevivesItemAfterEndTime() {
		var botUserId = await this._fixture.AddUserAsync(true);
		var itemId = await this._fixture.AddAuctionItemAsync(TimeSpan.FromMinutes(-10));

		await this.PlaceBidAsync(botUserId, itemId, 110);

		var item = await this.GetItemAsync(itemId);
		Assert.Equal(botUserId, item.CurrentHighestBidUserId);
		Assert.InRange((item.EndTime - DateTime.UtcNow).TotalSeconds, DatabaseFixture.MinimumEndTimeSeconds - 5, DatabaseFixture.MinimumEndTimeSeconds);
	}

	/// <summary>
	///     残り時間が最低残り時間を下回る入札では終了時刻が延長される。
	/// </summary>
	[Fact]
	public async Task ExtendsEndTimeNearTheEnd() {
		var userId = await this._fixture.AddUserAsync(lots: (1m, 200));
		var itemId = await this._fixture.AddAuctionItemAsync(TimeSpan.FromSeconds(20));

		await this.PlaceBidAsync(userId, itemId, 110);

		var remaining = (await this.GetItemAsync(itemId)).EndTime - DateTime.UtcNow;
		Assert.InRange(remaining.TotalSeconds, DatabaseFixture.MinimumEndTimeSeconds, DatabaseFixture.MinimumEndTimeSeconds + 10);
	}

	/// <summary>
	///     残り時間が十分にある入札では終了時刻が変わらない。
	/// </summary>
	[Fact]
	public async Task KeepsEndTimeWhenEnoughTimeRemains() {
		var userId = await this._fixture.AddUserAsync(lots: (1m, 200));
		var itemId = await this._fixture.AddAuctionItemAsync(TimeSpan.FromHours(1));
		var before = (await this.GetItemAsync(itemId)).EndTime;

		await this.PlaceBidAsync(userId, itemId, 110);

		Assert.Equal(before, (await this.GetItemAsync(itemId)).EndTime);
	}

	/// <summary>
	///     同じ金額の入札が同時に来ても 1 件だけ成立し、成立しなかったユーザーのポイントは減らない。
	/// </summary>
	[Fact]
	public async Task AcceptsOnlyOneOfConcurrentBids() {
		var userIds = new List<int>();
		for (var i = 0; i < 8; i++) {
			userIds.Add(await this._fixture.AddUserAsync(lots: (1m, 200)));
		}

		var itemId = await this._fixture.AddAuctionItemAsync(TimeSpan.FromHours(1));

		var results = await Task.WhenAll(userIds.Select(async userId => {
			try {
				await this.PlaceBidAsync(userId, itemId, 110);
				return true;
			} catch (ValidationCaliphException) {
				return false;
			}
		}));

		Assert.Single(results, x => x);
		var item = await this.GetItemAsync(itemId);
		Assert.Equal(110, item.CurrentPrice);
		Assert.Single(item.Bids);
		foreach (var userId in userIds) {
			Assert.Equal(userId == item.CurrentHighestBidUserId ? 150 : 200, await this.GetBalanceAsync(userId));
		}
	}

	/// <summary>
	///     独立したスコープで入札する。
	/// </summary>
	/// <param name="userId">ユーザー ID</param>
	/// <param name="itemId">商品 ID</param>
	/// <param name="amount">入札金額</param>
	private async Task PlaceBidAsync(int userId, int itemId, long amount) {
		await using var scope = this._fixture.CreateScope();
		var service = scope.ServiceProvider.GetRequiredService<IAuctionService>();
		await service.PlaceBidAsync(userId, new() { AuctionItemId = itemId, BidAmount = amount }, "127.0.0.1");
	}

	/// <summary>
	///     入札が成立しておらず、残高も変わっていないことを確認する。
	/// </summary>
	/// <param name="userId">ユーザー ID</param>
	/// <param name="itemId">商品 ID</param>
	/// <param name="expectedBalance">期待する残高</param>
	private async Task AssertNoBidAsync(int userId, int itemId, int expectedBalance) {
		var item = await this.GetItemAsync(itemId);
		Assert.Equal(100, item.CurrentPrice);
		Assert.Null(item.CurrentHighestBidUserId);
		Assert.Empty(item.Bids);
		Assert.Equal(expectedBalance, await this.GetBalanceAsync(userId));
		Assert.Empty(await this.GetTransactionsAsync(userId));
	}

	/// <summary>
	///     商品を入札履歴付きで取得する。
	/// </summary>
	/// <param name="itemId">商品 ID</param>
	/// <returns>商品</returns>
	private async Task<AuctionItem> GetItemAsync(int itemId) {
		await using var scope = this._fixture.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<CaliphDbContext>();
		return await db.AuctionItems.AsNoTracking().Include(x => x.Bids).SingleAsync(x => x.Id == itemId, TestContext.Current.CancellationToken);
	}

	/// <summary>
	///     ポイント残高を取得する。
	/// </summary>
	/// <param name="userId">ユーザー ID</param>
	/// <returns>残高</returns>
	private async Task<int> GetBalanceAsync(int userId) {
		await using var scope = this._fixture.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<CaliphDbContext>();
		return await db.Users.Where(x => x.Id == userId).Select(x => x.PointBalance).SingleAsync(TestContext.Current.CancellationToken);
	}

	/// <summary>
	///     ポイントロットを単価の安い順に取得する。
	/// </summary>
	/// <param name="userId">ユーザー ID</param>
	/// <returns>ロット</returns>
	private async Task<List<PointBalanceLot>> GetLotsAsync(int userId) {
		await using var scope = this._fixture.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<CaliphDbContext>();
		return await db.PointBalanceLots.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.UnitPrice).ToListAsync(TestContext.Current.CancellationToken);
	}

	/// <summary>
	///     ポイント取引を明細付きで取得する。
	/// </summary>
	/// <param name="userId">ユーザー ID</param>
	/// <returns>取引</returns>
	private async Task<List<PointTransaction>> GetTransactionsAsync(int userId) {
		await using var scope = this._fixture.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<CaliphDbContext>();
		return await db.PointTransactions.AsNoTracking().Include(x => x.Entries).Where(x => x.UserId == userId).ToListAsync(TestContext.Current.CancellationToken);
	}
}
