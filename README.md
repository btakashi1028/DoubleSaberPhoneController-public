# LINK — スマホで操作するPCゲーム集

スマホのブラウザーから姿勢とタッチを送り、PC画面のゲームを操作する試作ゲーム集です。
専用アプリは要りません。

<img src="media/thumbnail.png" alt="LINK" width="500">

接続とゲーム選択<br>
<img src="media/menu.gif" alt="接続とゲーム選択" width="300">

3つのゲーム<br>
<img src="media/play.gif" alt="3つのゲーム" width="300">

## コンセプト

画面には実機と同じ向きで動くスマホが映ります。
メニューではスマホの持ち方でゲームを選びます。持ち方を変えると画面のスマホに刃・翼・ハンドルが生えます。
各ゲームは同じ手順で始まります。半透明の目標どおりに構えて待つと開始します。
開始と同時に、その向きが「モニターの方向」として記録されます。
HUD とリザルトの型は3つに共通です。

| # | ゲーム | 持ち方 | 操作 |
| --- | --- | --- | --- |
| 01 | **PHASE BLADE** 斬る | 縦に持ち、画面を自分に向ける | スマホが柄で、上端から刃が伸びる。4点に来る敵をリングが閉じる瞬間に斬る。 |
| 02 | **VOID LANCER** 撃つ | 水平に寝かせ、上端をモニターへ | 傾けて操縦。タップで連射、長押しでチャージして離すとランス |
| 03 | **RING RUNNER** 駆ける | 横向きで画面を自分に向けて立て、両手でハンドルのように持つ | バイクは自動で進む。ハンドルのように回して曲がる。左の親指で長押しブレーキ、右の親指でタップするとブースト |


## 準備

Windows を前提にしています。

1. [Node.js](https://nodejs.org/)（LTS）をインストールし、`Server` フォルダーで `npm install` を実行します。
2. [cloudflared](https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/downloads/) の Windows 版をダウンロードし、`.tools/cloudflared.exe` として置きます。
3. Unity 6000.3.11f1 で `Unity` フォルダーを開くと、NativeWebSocket が Git 経由で自動的に入ります（Git のインストールが必要です）。
4. 実行ファイルが要る場合は、後述の「Unityで編集・実行」の手順でビルドすると `Build/DoubleSaber.exe` ができます。エディターで遊ぶだけならビルドは不要です。

## 遊び方

1. このフォルダーの `Start-Game.cmd` をダブルクリックします（ビルド済みの場合）。Unityエディターでは Play を押します。
2. HTTPS接続の準備が終わるとゲーム画面が開きます（通常数秒〜2分程度。インターネット接続が必要です）。
3. 画面のQRコードをスマホのカメラで読み取ります。iPhoneはSafariで開いてください。
4. 「接続」を押してセンサーを許可します。
5. 遊びたいゲームの持ち方で構えて、スマホの画面をタップします。下の3つのボタンで直接選ぶこともできます。

スマホ画面上部の MENU でメニューに戻ります。RESET を押すと、今の向きを基準にし直せます。
スマホの「画面の自動回転」はオフにしてください。
ゲーム画面を閉じるとサーバーとHTTPSトンネルも終了します。
スマホを落とさないように持ち、周囲に人や物がない場所で操作してください。

PC側のキー: `1` `2` `3` ゲームを開始、`Esc` メニューへ、`R` 基準リセット、`G` QR再取得。
スマホを繋がなくても、矢印キー（傾き・ハンドル）、`Space`（タップ・ブースト）、`↓`（ブレーキ）で一通り試せます。

## 自作譜面（PHASE BLADE）

PHASE BLADE を一度起動すると、`Charts/_template/` に内蔵曲の `song.wav` と `chart.json` が書き出されます。
`Charts/` に曲ごとのフォルダーを作って wav と `chart.json` を置くと、開始画面で曲を切り替えられます
（スマホの SONG / PCの `Tab`）。書式は `Charts/README.txt` を参照してください。

## 構成

- Unity 6000.3.11f1
- NativeWebSocket v2: `https://github.com/endel/NativeWebSocket.git#upm-2`
- `Unity/Assets/Scenes/DoubleSaber.unity`: カメラと `ArcadeHub` だけを置いたシーン
- `Unity/Assets/Scripts/`
  - `ArcadeHub.cs`: スマホとの接続、入力の解釈、接続画面とメニュー、ゲームの切り替え
  - `LinkPhone.cs`: 画面に映るスマホ（実機の姿勢を反映し、ゲームに応じて刃・翼・ハンドルに変形）と持ち方の判定
  - `ArcadeGame.cs`: 3作共通の土台（構えて始めるゲート、HUDの見出し、リザルト）
  - `PhaseBladeGame.cs` / `VoidLancerGame.cs` / `RingRunnerGame.cs`: 各ゲーム
  - `SongSynth.cs`: 曲の合成と譜面の生成・読み書き
  - `ArcadeFx.cs` / `ArcadeBloom.cs`: 共通の見た目（マテリアル、パーティクル、ベクターHUD、効果音、ブルーム）
- `Unity/Assets/Resources/ArcadeShaders/`: 専用シェーダー
- `Build/DoubleSaber.exe`: Windows用実行ファイル（ビルドすると作られます。リポジトリには含みません）
- `Server/`: Node.jsサーバー。`public/index.html` がスマホ側のコントローラー画面
- `.tools/cloudflared.exe`: スマホからHTTPS/WSSで接続するためのツール（各自で配置します。リポジトリには含みません）
- `Start-Game.ps1`: サーバー・HTTPSトンネル・ゲームの起動と終了を管理

HTTPS URLは起動のたびに自動取得し、QRコードへ反映します。
Cloudflare Quick Tunnelは試作・検証向けの一時URLです。ゲーム起動中のみ有効なので、ほかの人に共有しないでください。
公式資料: https://developers.cloudflare.com/tunnel/get-started/quick-tunnels/

## Unityで編集・実行

Unity Hubで、このフォルダー直下ではなく `Unity` フォルダーを開きます。
`Assets/Scenes/DoubleSaber.unity` がゲーム用シーンです。
EditorでPlayを押すと、サーバーとHTTPSトンネルが自動で起動し、準備ができるとQRが表示されます
（`Assets/Editor/PhoneServerLauncher.cs`）。Playを止めると両方とも終了します。`Start-Game.cmd` の起動は不要です。
すでに `Start-Game.cmd` が動いている場合は、そのサーバーをそのまま使います。
`Double Saber > Create demo scene` は現在のシーンを新しいシーンへ置き換えるため、未保存の編集がある場合は先に保存してください。

コード変更後のWindowsビルドは、Editorを閉じてプロジェクトのルートで次を実行できます。

```powershell
& "$env:LOCALAPPDATA/Unity/bin/unity.exe" run "$PWD/Unity" --timeout 600 -- -executeMethod PhoneGameSetup.Build -logFile "$PWD/.runtime/build.log"
```

ビルド時はシーンを再生成します。独自にシーンを編集した場合はUnityのBuild Profilesから通常のビルドを行ってください。

実行ファイルに `-demo blade`（`lancer` / `runner` / `menu`）を付けると自動操作で起動し、
`-shots <フォルダー>` を足すとスクリーンショットを保存して終了します（見た目の確認用）。

## 動作確認・トラブル対応

- 起動ログは `.runtime/` にあります。`server-error.log` と `tunnel-*.log` を確認してください。
- センサーが届かない場合はスマホのブラウザーのセンサー権限を確認してください。
- AndroidのBraveは「メニュー → 設定 → サイトの設定 → モーションセンサー」で使用を許可してから、ゲームのWebページを再読み込みしてください。設定項目が見つからない場合は同じURLをChromeで開けます。
- スマホの振動（被弾・ヒット時）はAndroidのみです。iPhoneのSafariは振動に対応していないため、代わりに画面が光ります。
- ポート8765が使用中なら、前回のゲームと起動用ターミナルを終了して再実行してください。
- サーバーが動いている状態で `cd Server` → `npm test` により、部屋接続、センサーとタッチの中継、QR画像生成、切断を検証できます。
- スマホの絶対位置は追跡していません。操作は向き・回転速度・加速度から作っています。
