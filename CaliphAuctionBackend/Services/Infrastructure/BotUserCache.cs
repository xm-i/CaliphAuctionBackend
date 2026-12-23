using CaliphAuctionBackend.Data;

namespace CaliphAuctionBackend.Services.Infrastructure;

public static class BotUserCache {
	private static int[] _ids = [];
	private static volatile bool _initialized;
	private static readonly Lock Lock = new();

	public static IReadOnlyList<int> AllBotUserIds {
		get {
			return _ids;
		}
	}

	public static void Initialize(IServiceProvider services) {
		if (_initialized) {
			return;
		}

		lock (Lock) {
			if (_initialized) {
				return;
			}

			using var scope = services.CreateScope();
			var db = scope.ServiceProvider.GetRequiredService<CaliphDbContext>();
			_ids = db.Users
				.Where(u => u.IsBotUser)
				.Select(u => u.Id)
				.ToArray();
			_initialized = true;
		}
	}

	/// <summary>
	///     BOT ユーザーを無作為に選ぶ。
	/// </summary>
	/// <param name="excludeUserId">除外するユーザー ID</param>
	/// <returns>ユーザー ID。選べる BOT がいない場合は null</returns>
	public static int? GetRandomBotUserId(int? excludeUserId = null) {
		return GetRandomBotUserId(excludeUserId is { } userId ? new HashSet<int> { userId } : new HashSet<int>());
	}

	/// <summary>
	///     BOT ユーザーを無作為に選ぶ。
	/// </summary>
	/// <param name="excludeUserIds">除外するユーザー ID の集合</param>
	/// <returns>ユーザー ID。選べる BOT がいない場合は null</returns>
	public static int? GetRandomBotUserId(IReadOnlySet<int> excludeUserIds) {
		var candidates = _ids.Where(id => !excludeUserIds.Contains(id)).ToArray();
		return candidates.Length == 0 ? null : candidates[Random.Shared.Next(candidates.Length)];
	}
}