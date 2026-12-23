using System.Collections.Concurrent;
using CaliphAuctionBackend.Services.Infrastructure;
using CaliphAuctionBackend.Utils;

namespace CaliphAuctionBackend.Services.Background;

/// <summary>
///     オークションごとに、入札に参加中の BOT ユーザーを管理する。複数のワーカーから同時に使用できる。
/// </summary>
public class BotParticipantStore {
	private static readonly IReadOnlyDictionary<int, double> AddProbabilityByCount = new Dictionary<int, double> {
		[0] = 1,
		[1] = 0.2,
		[2] = 0.2,
		[3] = 0.07,
		[4] = 0.03,
		[5] = 0.01,
		[6] = 0.01
	};

	private static readonly IReadOnlyDictionary<int, double> RemoveProbabilityByCount = new Dictionary<int, double> {
		[0] = 0,
		[1] = 0,
		[2] = 0.08,
		[3] = 0.1,
		[4] = 0.5,
		[5] = 0.7,
		[6] = 0.9
	};

	private readonly ConcurrentDictionary<int, List<int>> _participants = new();

	/// <summary>
	///     参加者を管理しているオークションの数
	/// </summary>
	public int Count {
		get {
			return this._participants.Count;
		}
	}

	/// <summary>
	///     次に入札する BOT ユーザーを選ぶ。確率に基づいて参加者を増減させる。
	/// </summary>
	/// <param name="auctionItemId">オークション商品 ID</param>
	/// <param name="currentHighestBidUserId">現在の最高入札者のユーザー ID。選定から除外する</param>
	/// <returns>ユーザー ID。選べる BOT がいない場合は null</returns>
	public int? Pick(int auctionItemId, int? currentHighestBidUserId) {
		var botUserIds = this._participants.GetOrAdd(auctionItemId, _ => []);
		lock (botUserIds) {
			var needsOpponent = botUserIds.Count == 1 && botUserIds[0] == currentHighestBidUserId;
			if (needsOpponent || MathUtils.Chance(AddProbabilityByCount.GetValueOrDefault(botUserIds.Count, 0))) {
				if (AddParticipant(botUserIds, currentHighestBidUserId) is { } addedUserId) {
					return addedUserId;
				}
			}

			var candidates = botUserIds.Where(id => id != currentHighestBidUserId).ToArray();
			if (candidates.Length == 0) {
				return null;
			}

			var pickedUserId = candidates[Random.Shared.Next(candidates.Length)];
			if (MathUtils.Chance(RemoveProbabilityByCount.GetValueOrDefault(botUserIds.Count, 1))) {
				botUserIds.RemoveAt(Random.Shared.Next(botUserIds.Count));
			}

			return pickedUserId;
		}
	}

	/// <summary>
	///     オークションの参加者情報を破棄する。
	/// </summary>
	/// <param name="auctionItemId">オークション商品 ID</param>
	public void Remove(int auctionItemId) {
		this._participants.TryRemove(auctionItemId, out _);
	}

	/// <summary>
	///     まだ参加していない BOT ユーザーを参加者に加える。
	/// </summary>
	/// <param name="botUserIds">参加中の BOT ユーザー ID</param>
	/// <param name="currentHighestBidUserId">現在の最高入札者のユーザー ID</param>
	/// <returns>加えたユーザー ID。加えられる BOT がいない場合は null</returns>
	private static int? AddParticipant(List<int> botUserIds, int? currentHighestBidUserId) {
		HashSet<int> excludeUserIds = [.. botUserIds];
		if (currentHighestBidUserId is { } highestBidUserId) {
			excludeUserIds.Add(highestBidUserId);
		}

		var nullableBotUserId = BotUserCache.GetRandomBotUserId(excludeUserIds);
		if (nullableBotUserId is { } botUserId) {
			botUserIds.Add(botUserId);
		}

		return nullableBotUserId;
	}
}
