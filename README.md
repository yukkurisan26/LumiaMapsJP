# Lumia Maps JP

Windows 10 Mobile（1703 / 1709）向けの日本語対応ネイティブ UWP 地図・ナビゲーションアプリ（`1.0.6.0`）です。  
UTF-8 での日本語検索、BRouter（TLS 1.2）による車・徒歩ルート検索、音声付きターンバイターン案内、端末のアクセントカラーに連動する Metro UI を備えています。

## スクリーンショット（Lumia 950 実機）
| 地図画面（Metro UI） | 検索・ルート・地点カード | ナビゲーション（案内中） |
| :---: | :---: | :---: |
| <img src="docs/screenshots/map.jpg" alt="地図画面" width="240" /> | <img src="docs/screenshots/route.jpg" alt="検索とルート" width="240" /> | <img src="docs/screenshots/navigation.jpg" alt="ナビゲーション" width="240" /> |

## 主な機能
- **日本語地図タイル表示**：`地図` / `航空` / `渋滞` の 3 レイヤー切替（ネイティブ `MapControl`＋ラスタタイル）
- **文字化けしない日本語ハイブリッド検索**：生バイト列を UTF-8 で明示デコードし、以下を並列検索
  - Photon（あいまい日本語検索）
  - 国土地理院 住所検索 API
  - OpenStreetMap Nominatim（日本語）
  - Yahoo! ローカルサーチ API（任意・アプリ内 `設定` から各自の無料 Client ID を入力可能。近距離 20 km＋全国の 2 並列検索）
  - `緯度, 経度` の直接座標入力・長押しでの逆ジオコーディング
- **ルート検索**：Windows 10 Mobile 1709 の TLS 1.2 に対応した BRouter API（`car-fast` / `shortest`）
- **ターンバイターン案内（`案内開始`）**：GPS 追従・進行方向回転・チルト、次アクションの矢印と距離表示、日本語 TTS 音声案内（ミュート切替可）、コース逸脱時の自動リルート、到着通知、画面スリープ抑止
- **Metro UI**：角丸なし・ダーククローム・端末アクセントカラー連動（`SystemControlBackgroundAccentBrush`）、下部コマンドバー（`地図/航空/渋滞`・`現在地`・`設定`）

## テスト済みの端末
- Microsoft Lumia 950（Snapdragon 808 / 3GB RAM / Windows 10 Mobile 1709）

## インストール
1. [Releases](../../releases) から `LumiaMaps.JP.appx` をダウンロード
2. 開発者モードを有効にする
3. `WinAppDeployCmd.exe` または Device Portal 等からインストール

※ このリポジトリは **Private** 用です。Releases の `LumiaMaps.JP.appx` にはローカル用 Yahoo! Client ID が同梱されているため、**リポジトリを Public に切り替える前には必ず該当 Release を削除し、Client ID を再発行してください。**  
※ 自己署名証明書で署名されています。端末環境によっては自身の証明書で再署名してインストールしてください。

## ビルド方法
### 環境
- Visual Studio 2017/2019/2022（UWP 開発ワークロード）または Build Tools
- Windows 10 SDK（`10.0.17763.0`）
- 対象: Windows 10 Mobile 1703（MinVersion `10.0.15063.0`）

### Yahoo! Client ID を任意で内蔵してビルドする場合
1. [Yahoo! デベロッパーネットワーク](https://developer.yahoo.co.jp/) で Client ID（ID連携を利用しない）を取得
2. `Config/yahoo.local.txt` に Client ID のみ保存（`.gitignore` 対象のため Git には入りません）
3. `Release | ARM` でビルド（`/p:PublicBuild=true` を付けると `yahoo.local.txt` を除外してビルド可能）

## 注意事項
- 非公式の個人プロジェクトです。ルート案内・地図情報の正確性は保証されませんので、実際の運転・歩行時は交通標識や周囲の安全を優先してください。
- 外部タイル・検索・ルート API の利用にあたっては、各サービスの利用規約・制限に従ってください。
