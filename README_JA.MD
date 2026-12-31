# VOCALOID Patcher

[<img src="./res/lang_zh.svg" alt="阅读中文版" height="28">](./README.MD)
[<img src="./res/lang_en.svg" alt="Read this in English" height="28">](./README_EN.MD)

VOCALOID Patcher は `VOCALOID7 Editor` に直接読み込まれ、画面の翻訳、ピアノロールの補助機能、一括処理ツール、プロジェクト形式の変換を追加するパッチです。

- 翻訳データ：`7.0.0.1`
- 動作確認済み：`7.0.0.1`

> `3.0.0` 以降、このパッチは VOCALOID7 のみをサポートします。VOCALOID 6 をお使いの方は引き続き `2.3.x` をご利用ください。

作者自身が VOCALOID7 を常用しているわけではないため、すべてのプロジェクトを網羅できているわけではありません。翻訳や変換の問題を報告する際は、エディターのバージョン、元の形式、再現手順、可能であれば最小構成のサンプルプロジェクトを添えてください。

## インストール

1. [Releases](https://github.com/IzumiiKonata/VOCALOIDPatcher/releases) から最新版をダウンロードします。
2. `README.txt` を除くファイルを `C:\Program Files\VOCALOID7\Editor` にコピーし、既存のファイルを上書きします。
3. エディターを起動してプロジェクトを開きます。メニューバーに `VOCALOID Patcher` が表示されれば導入完了です。

VOCALOID7 を別の場所にインストールしている場合は、実際の Editor ディレクトリへコピーしてください。

![VOCALOID Patcher menu](./res/screenshot.png)

## 機能

### 画面の翻訳

エディターのリソースと、一部のハードコードされたラベルを翻訳します。翻訳は外部 XML ファイルに保存されているため、パッチを再ビルドせずに言語の切り替えや修正ができます。

### ピアノロール

- 現在のピアノロールに他トラックのノートを表示します。ミュート中のトラックは除外できます。
- ノート上に `C4`、`F#3` などの音名を表示します。
- 角丸ノート、歌詞の垂直中央揃え。
- 中国語の歌声ライブラリで漢字を直接入力できます。音符には元の漢字が残り、1文字ずつ入力すると読み方を選べます。多言語 AI 音源では先頭の音符を中国語に設定してください。
- プロジェクトを開き直すときや共有先でも漢字入力を有効にしてください。無効にすると、音素の再計算で漢字の発音が既定の母音に戻ることがあります。
- 右下に現在のボイスバンクのカバーを表示します。ボイスバンクごとに立ち絵、サイズ、不透明度を設定できます。
- 静止画、アニメーション `GIF`、`MP4` などの動画に対応します。
- タッチパッドによるピアノロールの横スクロール。

![Show notes from other tracks](./res/show_other_notes.png)
![Show note pitch](./res/show_note_pitch.png)
![Rounded notes](./res/rounded_notes.png)
![Centered lyrics](./res/centered_notes_b.png)

### 一括処理ツール

- 選択したノートの歌詞をまとめて置換します。
- 現在のグリッドに合わせてノートの長さをクォンタイズします。
- 3 度からオクターブまでの上下ハモリを生成し、既存または新規トラックへ書き込みます。
- ピアノロールの右クリックメニューから、8 分・16 分の Swing / Shuffle プリセットを適用します。

### プロジェクト形式の変換

エディターが標準で扱う形式に加えて、次の形式をインポート・エクスポートできます。

`USTX`、`UST`、`SVP`、`S5P`、`VSQ`、`VSQX`、`VPR`、`CCS`、`TSSln`、`ACEP`、`VVProj`、`PPSF`、`DV`、`TLPX`、`TLP`、`SVIP`、`DS`、`AISP`、`Y77`、`VOG`、`MusicXML`、`OpenSVIP JSON`、`UFData`。

歌詞は `LRC`、`SRT`、`ASS` として書き出すこともできます。

変換処理は [LibreSVIP](https://github.com/SoulMelody/LibreSVIP) から移植し、VOCALOID7 のプロジェクトモデルに合わせて調整しています。

- ファイル選択後、その形式で利用できる変換設定を表示します。ドラッグ＆ドロップでも同じ設定を使用します。
- ピッチ、音量、ブレシネス、ジェンダー、強さのカーブを VOCALOID のコントローラーと相互変換します。
- SVP の読み込みでは、既定のビブラート、Instant Pitch、ブレスノート、ノートグループを処理します。ビブラートの振幅計算は LibreSVIP 本家に合わせています。
- 形式に伴奏トラックが含まれている場合は、そのトラックも引き継ぎます。VPR の埋め込み音声は必要に応じて展開できます。
- 歌詞の文字コード、歌手・言語、サンプリング間隔、字幕の改行、対象トラックなど、形式固有の設定も利用できます。

変換元と変換先ではデータモデルが完全には一致しません。変換後はピッチカーブ、音素、ブレス、伴奏位置を確認してください。PPSF は新しい ZIP/JSON 形式に対応していますが、旧バイナリ形式には対応していません。

### その他

- 設定した間隔で現在のプロジェクトを自動保存します。
- エディター内にリアルタイムスペクトラムを表示します。ASIO 使用時は取得できない場合があります。

## デバッグ

VOCALOID7 の起動中に左 `Shift` を押し続けると、パッチのログを表示するコンソールが開きます。起動失敗、変換エラー、互換性問題を報告する際は、関連するログも添えてください。

## 開発

`C:\Program Files\VOCALOID7\Editor` に VOCALOID7 がインストールされている必要があります。プロジェクトは `.NET 10` をビルドします。

```powershell
dotnet build VOCALOIDPatcher\VOCALOIDPatcher.csproj -c Release
```

Release ビルドでは依存関係を次の DLL に統合します。

```text
VOCALOIDPatcher\bin\Release\net10.0-windows\out\Microsoft.Xaml.Behaviors.dll
```

開発中は `mklink` でこの DLL をエディターのディレクトリへリンクすると、ビルドのたびにコピーする必要がありません。

### 翻訳の更新

`ResourceTranslationComparer` を実行すると、次の項目を確認できます。

- 追加された未翻訳のリソース。
- エディターで使用されなくなったリソース。
- `HardcodedPropertyMap.xml` に追加すべきハードコードされたラベル。
- 古くなった翻訳キーや重複したキー。

`--write-map` を付けると、整理済みの `HardcodedPropertyMap.generated.xml` も生成されます。
