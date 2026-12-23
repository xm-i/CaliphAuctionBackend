namespace CaliphAuctionBackend.Tests.Infrastructure;

/// <summary>
///     データベースを共有するテストのコレクション定義。
/// </summary>
[CollectionDefinition(Name)]
public class DatabaseCollection : ICollectionFixture<DatabaseFixture> {
	/// <summary>
	///     コレクション名
	/// </summary>
	public const string Name = "Database";
}
