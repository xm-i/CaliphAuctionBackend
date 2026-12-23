using System.Collections.Concurrent;
using CaliphAuctionBackend.Data;
using CaliphAuctionBackend.Models;
using CaliphAuctionBackend.Services.Background;
using CaliphAuctionBackend.Services.Infrastructure;
using CaliphAuctionBackend.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaliphAuctionBackend.Tests.Background;

/// <summary>
///     入札に参加中の BOT ユーザーの管理に関するテスト。
/// </summary>
/// <param name="fixture">データベースフィクスチャ</param>
[Collection(DatabaseCollection.Name)]
public class BotParticipantStoreTests(DatabaseFixture fixture) {
	private readonly DatabaseFixture _fixture = fixture;

	/// <summary>
	///     BOT 同士の入札が長く続いても、常に最高入札者以外の BOT を選べる。
	/// </summary>
	[Fact]
	public void AlwaysPicksBotOtherThanHighestBidder() {
		var store = new BotParticipantStore();
		for (var itemId = 0; itemId < 5000; itemId++) {
			int? highestBidUserId = null;
			for (var i = 0; i < 100; i++) {
				var picked = store.Pick(itemId, highestBidUserId);
				Assert.NotNull(picked);
				Assert.NotEqual(highestBidUserId, picked);
				Assert.Contains(picked.Value, BotUserCache.AllBotUserIds);
				highestBidUserId = picked;
			}
		}
	}

	/// <summary>
	///     複数のスレッドから同時に選定と破棄を行っても例外が起きず、破棄後には何も残らない。
	/// </summary>
	[Fact]
	public void SupportsConcurrentUse() {
		var store = new BotParticipantStore();
		var errors = new ConcurrentQueue<Exception>();

		Parallel.For(0, 200_000, new() { MaxDegreeOfParallelism = 16, CancellationToken = TestContext.Current.CancellationToken }, i => {
			try {
				store.Pick(i % 5000, null);
				if (i % 7 == 0) {
					store.Remove(i % 5000);
				}
			} catch (Exception ex) {
				errors.Enqueue(ex);
			}
		});

		Assert.Empty(errors);
		for (var itemId = 0; itemId < 5000; itemId++) {
			store.Remove(itemId);
		}

		Assert.Equal(0, store.Count);
	}

	/// <summary>
	///     オークションが終了すると参加者情報が破棄される。
	/// </summary>
	[Fact]
	public async Task WorkerRemovesParticipantsWhenAuctionEnds() {
		var cancellationToken = TestContext.Current.CancellationToken;
		var userId = await this._fixture.AddUserAsync();
		var itemId = await this._fixture.AddAuctionItemAsync(TimeSpan.FromSeconds(-1));
		await using var scope = this._fixture.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<CaliphDbContext>();
		db.PointPurchases.Add(new() { UserId = userId, Points = 1000, AmountPaid = 1000, ExternalTokenJti = Guid.NewGuid().ToString("N") });
		await db.SaveChangesAsync(cancellationToken);
		await db.AuctionItems.Where(x => x.Id == itemId)
			.ExecuteUpdateAsync(x => x.SetProperty(y => y.CurrentHighestBidUserId, userId).SetProperty(y => y.MinimumPrice, 100), cancellationToken);
		var store = new BotParticipantStore();
		store.Pick(itemId, null);

		var worker = new AutoBidWorker(itemId, scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>(), store, NullLogger<AutoBidWorker>.Instance);
		await worker.RunAsync(cancellationToken);

		var status = await db.AuctionItems.Where(x => x.Id == itemId).Select(x => x.Status).SingleAsync(cancellationToken);
		Assert.Equal(AuctionStatus.Ended, status);
		Assert.Equal(0, store.Count);
	}
}
