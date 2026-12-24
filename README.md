<div align="center">
   <img src="docs/images/logo.png" alt="Caliph Auction Logo" width="200" />
</div>

# Caliph Auction Backend

## 免責事項

本プロジェクトは、過去に詐欺目的で運営されていたペニーオークションサイトの再現です。このコードベース上での実装は研究・教育目的であり、実際の金銭のやり取りは発生しません。本バックエンドを実際の決済システムと連携させて商用利用することは禁止されています。

## 概要

.NET 10 (ASP.NET Core) で構築されたペニーオークション型リアルタイムアプリケーションの REST API サーバ。SignalR Hub による低遅延な入札更新ブロードキャスト、EF Core コードファーストマイグレーション、複数の HostedService による非同期バックグラウンド処理を備えます。本番サイト: https://www.caliphauction.com/

## 関連リポジトリ

| 名前 | リンク | 役割 / 概要 |
|------|--------|-------------|
| Frontend | https://github.com/xm-i/CaliphAuctionFront | SPA / Vue3 / SignalR クライアント |
| Backend (本リポジトリ) | https://github.com/xm-i/CaliphAuctionBackend | REST API / 入札 BOT / SignalR Hub |
| Infrastructure | https://github.com/xm-i/CaliphAuctionInfrastructure | IaC / CI/CD / 環境構築スクリプト |
| Assets | https://github.com/xm-i/CaliphAuctionAssets | 商品画像 / 初期データ SQL |

※ ライセンスはいずれも「ソース公開 (再頒布不可)」ポリシーに準拠（各 README を参照）。

## 技術要件

| 項目 | バージョン |
|------|-----------|
| .NET SDK | 10.0 |
| PostgreSQL | 15+ |

## 主要技術スタック

| 分類 | 技術 |
|------|------|
| フレームワーク | ASP.NET Core 10 (Minimal Hosting) |
| 言語 | C# (`LangVersion` は `preview`) / .NET 10 |
| ORM | Entity Framework Core 10 + Npgsql |
| データベース | PostgreSQL 15+ |
| リアルタイム通信 | ASP.NET Core SignalR |
| 認証 | JWT Bearer (Microsoft.AspNetCore.Authentication.JwtBearer 10) |
| バックグラウンド処理 | IHostedService (AutoBid / AuctionTopUp) |
| API ドキュメント | Microsoft.AspNetCore.OpenApi (開発環境のみ) |

## 核心機能

### リアルタイム入札更新

`Hubs/AuctionHub.cs` が SignalR Hub エンドポイント (`/auctionHub`) を公開します。入札発生時にサーバ側で `ReceiveBidUpdate` イベントをブロードキャストし、オークション終了時に `ReceiveAuctionClosed` を送信します。クライアントは `SetVisibleItems` メッセージで表示中アイテム ID 群を送信でき、サーバ側でブロードキャスト対象を最適化します。

### 自動入札 (AutoBid) HostedService

`Services/Background/AutoBidCoordinatorService.cs` が `AutoBid:DiscoveryIntervalSeconds` ごとに終了間近の商品を探し、商品ごとに `AutoBidWorker` を起動してボット入札と終了処理を行います。入札に参加中のボットは `BotParticipantStore` が商品ごとに管理します。`BotUserCache` によりボット ユーザ情報を起動時にメモリキャッシュします。

### オークション時間延長ロジック

入札時の残り時間が `Auction:MinimumEndTimeSeconds` を下回る場合、残り時間を「`Auction:MinimumEndTimeSeconds` + 入札時の残り時間の半分」に延長します。

終了時刻を過ぎた商品への入札は拒否します。ボットだけは入札でき、サーバ停止などで終了時刻を過ぎたまま残ったオークションを再開させます。

### ポイント管理

PointTransaction / PointTransactionEntry / PointBalanceLot の 3 層構造でポイントの付与・消費・ロット管理を行います。キャンペーン (登録ボーナス等) は設定駆動で追加可能です。

### 認証とセキュリティ

パスワードは PBKDF2 ベースのソルト付きハッシュで保存します (`Utils/SecurityUtils.cs`)。JWT 署名検証 (Issuer / SymmetricSecurityKey)、フォールバックポリシーによる全エンドポイントの認証必須化、ログイン失敗 (存在しないアカウントへの試行を含む) の DB 記録による IP ブルートフォース対策を実装しています。

### カスタム例外ハンドリング

`CaliphException` サブクラス (ValidationCaliphException, AuthenticationFailedCaliphException 等) をスローすると、`CaliphExceptionHandlingMiddleware` が一貫した JSON レスポンスに変換します。

```json
{ "message": "<message>", "status": 400 }
```

未処理例外は 500 と固定メッセージ `Internal Server Error` を返し、詳細はログにだけ出力します。

## スクリーンショット

![list](docs/images/home.png)

## アーキテクチャ

### リクエストパイプライン

```
HTTP リクエスト
    ↓
HttpsRedirection
    ↓
ForwardedHeaders ミドルウェア (リバースプロキシ対応)
    ↓
CORS ポリシー (DefaultCorsPolicy)
    ↓
Authentication / Authorization
    ↓
RequestLoggingMiddleware
    ↓
CaliphExceptionHandlingMiddleware
    ↓
Controller / Hub エンドポイント
    ├─ Controllers/           (REST API)
    └─ Hubs/AuctionHub.cs     (SignalR)
```

### サービス層

```
Controllers (HTTP 受付)
    ↓
Services/Implementations/     (ドメインロジック、属性ベース自動 DI 登録)
    ↓
Data/CaliphDbContext.cs        (EF Core / Npgsql)
    ↓
PostgreSQL
```

### バックグラウンド処理

```
IHostedService
    ├─ AuctionTopUpService       (開催中の商品数を保つための補充)
    └─ AutoBidCoordinatorService (ボット入札・終了処理のワーカー管理)
```

### ファイル構成

```
CaliphAuctionBackend/
  Controllers/
    AuctionController.cs         # オークション一覧・詳細・入札 API
    UserController.cs            # 認証・ユーザ登録 API
    PointsController.cs          # ポイント残高・チャージ API
    PurchasesController.cs       # 購入履歴 API
    MyPageController.cs          # マイページ情報 API
    External/                    # 外部決済連携 Controller 群

  Data/
    CaliphDbContext.cs            # DbContext・タイムスタンプ自動設定
    Migrations/                  # EF Core マイグレーションファイル

  Hubs/
    AuctionHub.cs                # SignalR Hub (入札イベント管理)

  Middleware/
    CaliphExceptionHandlingMiddleware.cs
    RequestLoggingMiddleware.cs

  Models/                        # EF Core エンティティ
    BaseEntity.cs                # 共通タイムスタンプ基底クラス
    AuctionItem.cs
    Bid.cs
    User.cs
    PointTransaction.cs
    ...

  Services/
    Background/                  # IHostedService 実装・設定オプションクラス
    Implementations/             # ドメインサービス (自動 DI 登録)
    Interfaces/                  # サービスインタフェース定義
    Infrastructure/              # BotUserCache (ボット ユーザのキャッシュ)

  Dtos/                          # API 入出力 DTO
  Exceptions/                    # CaliphException サブクラス群
  Utils/
    SecurityUtils.cs             # パスワードハッシュ / JWT 生成
    MathUtils.cs
    Attributes/                  # DI 自動登録属性

  Program.cs                     # エントリポイント・DI・パイプライン構成
  appsettings.json               # 既定の設定値 (開発用)

CaliphAuctionBackend.Tests/      # テスト
```

## セットアップ手順

### 1. リポジトリのクローンと依存解決

```bash
git clone https://github.com/xm-i/CaliphAuctionBackend.git
cd CaliphAuctionBackend
dotnet restore
```

### 2. データベースの準備

PostgreSQL 15+ が必要です。Docker を使用する場合:

```bash
docker run -d --name caliph-pg -p 5432:5432 \
  -e POSTGRES_PASSWORD=caliph \
  -e POSTGRES_USER=caliph \
  -e POSTGRES_DB=caliph \
  postgres:15
```

### 3. 設定

開発用の既定値が `CaliphAuctionBackend/appsettings.json` に入っているため、手順 2 のデータベースを使う場合はそのまま起動できます。

値を変える場合は、同じフォルダに `appsettings.Development.json` を作成し、変えるキーだけを書きます。

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Database=caliph;Username=caliph;Password=caliph"
  },
  "Cors": {
    "AllowedOrigins": [ "http://localhost:8080" ]
  }
}
```

### 4. マイグレーション適用

```bash
dotnet tool install --global dotnet-ef
dotnet ef database update \
  --project CaliphAuctionBackend/CaliphAuctionBackend.csproj
```

### 5. 初期データの投入

カテゴリ・商品・ボット ユーザ・登録ボーナスのキャンペーン・ポイントプランを登録します。登録ボーナスは `Id` が 0 のキャンペーンに紐づくため、投入しないとユーザ登録に失敗します。

```bash
git clone https://github.com/xm-i/CaliphAuctionAssets.git ../CaliphAuctionAssets
docker exec -i caliph-pg psql -U caliph -d caliph < ../CaliphAuctionAssets/sql/init.sql
```

### 6. 開発サーバの起動

```bash
dotnet dev-certs https --trust
dotnet run --project CaliphAuctionBackend/CaliphAuctionBackend.csproj --launch-profile https
```

`https://localhost:5000` と `http://localhost:5018` で起動します。フロントエンドの開発用設定は `https://localhost:5000` に接続します。`--launch-profile` を省略した場合は `http://localhost:5018` だけで起動します。

OpenAPI ドキュメントは `/openapi/v1.json` で参照できます (Development のみ)。認証が必要なため、ログイン API で取得した JWT を `Authorization: Bearer <token>` で付けてください。

## テスト

テストは PostgreSQL に接続して実行します。「データベースの準備」で起動したコンテナをそのまま使えます。

```bash
dotnet test
```

テスト用データベース `caliph_test` は実行のたびに削除して作り直します。接続先は環境変数 `TEST_DB_CONNECTION` で変更できます。

PR と `master` への push では `.github/workflows/ci.yml` がビルドとテストを実行します。

## 環境変数

| キー | 説明 |
|------|------|
| `ConnectionStrings:DefaultConnection` | PostgreSQL 接続文字列 |
| `Jwt:Key` | JWT 署名キー (十分な長さ) |
| `Jwt:Issuer` | JWT 発行者名 |
| `Jwt:ExpireMinutes` | JWT 有効期限 (分) |
| `ExternalPaymentJwt:Key` | 外部決済連携用トークン署名キー |
| `ExternalPaymentJwt:Issuer` | 外部決済連携用トークン発行者名 |
| `ExternalPaymentJwt:ExpireMinutes` | 外部決済連携用トークン有効期限 (分) |
| `Security:PasswordPepper` | パスワードハッシュに加えるペッパー。変更すると既存ユーザはログインできなくなる |
| `Cors:AllowedOrigins` | 許可オリジン配列 (`AllowCredentials` のため `*` 不可) |
| `Auction:MinimumEndTimeSeconds` | 入札後に確保する最低残り秒数。下回ると時間を延長する |
| `Auction:ActiveTargetCount` | 同時に開催する商品数 |
| `Auction:TopUpIntervalSeconds` | 商品の補充を確認する間隔 (秒) |
| `AutoBid:DiscoveryIntervalSeconds` | ボット入札の対象商品を探す間隔 (秒) |
| `Points:RegistrationBonus` | 登録時付与ポイント数 |

## マイグレーション

本番サーバに SDK を配置しない運用方針のため、DDL は手動管理です。

ローカルでのマイグレーション追加とスクリプト出力:

```bash
dotnet ef migrations add AddSomething \
  --project CaliphAuctionBackend/CaliphAuctionBackend.csproj
dotnet ef migrations script -o diff.sql
```

## デプロイ (GitHub Actions)

ワークフロー: `.github/workflows/build-publish.yml`

1. `dotnet build` (`Release` / `/warnaserror`) でビルドを検証
2. `dotnet publish` (`Release` / `UseAppHost=false`)
3. `deploy` ジョブ内で Secrets / Variables から `out/appsettings.json` を生成（GitHub Actions Artifact は使用しない）
4. `app.tar.gz` を SSH / SCP 経由でサーバ上の一時ディレクトリへ転送し、`DEPLOY_PATH` に展開後に削除
5. systemd ユニット (`caliph-backend.service`) を再起動

必要 Secrets: `DB_CONNECTION`, `JWT_KEY`, `EXTERNAL_JWT_KEY`, `PASSWORD_PEPPER`, `SSH_KEY`, `DEPLOY_HOST`
必要 Variables: `CORS_ALLOWED_ORIGINS`

`DEPLOY_HOST` にはサーバーの IP アドレスを設定します。`caliphauction.com` は Cloudflare の IP に解決され、SSH では接続できません。

## セキュリティ上の注意

- JWT 秘密鍵は必ず Secrets / Vault で管理し、設定ファイルにハードコードしない
- 自動マイグレーション (`Database.MigrateAsync`) は本番環境で実行しない
- `Cors:AllowedOrigins` に `*` ワイルドカードは使用不可 (`AllowCredentials` と非互換)
- SQL ログは本番環境で抑制する (接続文字列・クエリの漏えい防止)
- `ForwardedHeaders` ミドルウェアの `KnownProxies` にはリバースプロキシ IP のみを登録する

## ライセンス

このリポジトリは「ソースコード閲覧・学習目的での公開」であり、一般的な OSS ライセンス (MIT / Apache など) ではありません。いわゆる Source-Available ポリシーです。

### 許可される行為

- 個人的または社内での学習・参考・評価
- 自身の環境でのビルド・実行・検証
- 一部コード断片 (短い抜粋) を引用した技術記事等への掲載 (出典明記が条件)

### 禁止される行為 (明示的に許可しない)

- 本リポジトリ全体または実質的主要部分の再頒布 (フォークを含む公的再公開)
- コードの改変版を公衆に提供 / ホスティング / SaaS として提供
- ライセンス互換を前提とした他 OSS への組み込み
- 商用目的 (利用・販売・再販) での使用

### 追加注意

- 上記に該当しない利用 (教材化 / セミナー利用 / 研究引用 など) を希望する場合は事前に相談してください。
- いつでもライセンス/公開方針を変更・終了する可能性があります。
- Issue / PR は受け付けますが、マージ/反映は保証されません。

将来的に OSS ライセンスへ移行する場合は明示的に本節を置き換えます。それまでは本記述が優先します。

## クイック参照

| 領域 | ファイル |
|------|----------|
| エントリポイント・DI 構成 | `Program.cs` |
| 例外ハンドラ | `Middleware/CaliphExceptionHandlingMiddleware.cs` |
| DbContext | `Data/CaliphDbContext.cs` |
| JWT 設定 | `appsettings.json` (`Jwt.*`) |
| SignalR Hub | `Hubs/AuctionHub.cs` |
| バックグラウンドサービス | `Services/Background/` |
| セキュリティユーティリティ | `Utils/SecurityUtils.cs` |
| 入札サービス | `Services/Implementations/AuctionService.cs` |

## 問い合わせ
改善提案 / バグ報告は Issue へ。重大なセキュリティ懸念は公開前に直接連絡してください。
