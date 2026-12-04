# SPDX-FileCopyrightText: 2026 ReikaDE contributors
# SPDX-License-Identifier: MIT

# ギャラリーのテキスト。

gallery-title = Reika ギャラリー

gallery-greeting = { $period ->
        [morning] おはようございます
        [afternoon] こんにちは
       *[evening] こんばんは
    }、{ $name }さん。

gallery-storage = { $total } GB 中 { $used } GB 使用

gallery-files = { $count ->
        [0] ファイルはありません
       *[other] ファイル { $count } 件
    }

gallery-today = 今日は{ $date }です。

gallery-file-menu = ファイル
    .accesskey = F

gallery-language = 言語
gallery-language-english = English
gallery-language-japanese = 日本語
gallery-language-pseudo = 疑似

## ページと切り替え

gallery-page-controls = コントロール
gallery-page-fields = 入力と選択
gallery-page-menus = メニューとポップアップ
gallery-page-text = 文字とアイコン
gallery-page-language = 言語
gallery-theme = テーマ
gallery-theme-night = Night
gallery-theme-smog = Smog

## コントロール

gallery-buttons = ボタン
gallery-button-apply = 適用
gallery-button-cancel = キャンセル
gallery-button-details = 詳細
gallery-button-shut-down = シャットダウン
gallery-button-lock = ロック
gallery-button-unavailable = 使用不可
gallery-toggles = スイッチ
gallery-toggle-group = ウィンドウをまとめる
gallery-toggle-labels = ラベルを表示
gallery-segmented = パネルの位置
gallery-position-bottom = 下
gallery-position-top = 上
gallery-position-left = 左
gallery-position-right = 右
gallery-sliders = レベル
gallery-volume = 音量
gallery-microphone = マイク
gallery-muted = ミュート
gallery-percent = { $value }%

## 入力と選択

gallery-text-fields = テキスト入力
gallery-device-name = デバイス名
gallery-device-name-hint = ネットワーク上の他のデバイスに表示されます。
gallery-search = 検索
gallery-search-placeholder = アプリと設定を検索
gallery-command = コマンド
gallery-locked = ロック中
gallery-select = タイムゾーン
gallery-zone-new-york = ニューヨーク
gallery-zone-london = ロンドン
gallery-zone-berlin = ベルリン
gallery-zone-tokyo = 東京
gallery-zone-sydney = シドニー
gallery-zone-honolulu = ホノルル
gallery-output = 出力
gallery-output-speakers = スピーカー
gallery-output-speakers-detail = 内蔵オーディオ
gallery-output-headphones = ヘッドホン
gallery-output-headphones-detail = 前面ジャック
gallery-output-hdmi = HDMI-A-1
gallery-output-hdmi-detail = モニターのスピーカー

## メニューとポップアップ

gallery-menu-new-window = 新しいウィンドウ
gallery-menu-open = 開く…
gallery-menu-recent = 最近使ったもの
gallery-menu-recent-notes = メモ
gallery-menu-recent-plans = 計画
gallery-menu-show-hidden = 隠しファイルを表示
gallery-menu-view = 表示
gallery-menu-view-list = 一覧
gallery-menu-view-grid = グリッド
gallery-menu-quit = 終了
gallery-menu-edit = 編集
    .accesskey = E
gallery-context = 右クリックでメニュー
gallery-tooltip = ここを指すとツールチップ
gallery-tooltip-text = ツールチップはメニューと同じ見た目です。
gallery-applet-audio = オーディオ
gallery-applet-settings = オーディオの設定
gallery-applet-footer = 変更はすぐに反映されます。
gallery-dialog-keep = このディスプレイ設定を保持しますか？
gallery-dialog-keep-body = 15 秒後に元の設定に戻ります。
gallery-dialog-revert = 元に戻す
gallery-dialog-keep-changes = 変更を保持
gallery-dialog-delete = 3 個のファイルを削除しますか？
gallery-dialog-delete-body = 元に戻すことはできません。
gallery-dialog-delete-confirm = 削除
gallery-dialog-keep-editing = 編集を続ける

## 文字とアイコン

gallery-type-display = こんばんは
gallery-type-title = ウィンドウの動作
gallery-type-heading = パネルとタスクバー
gallery-type-label = お気に入り
gallery-type-body = 同じプログラムのウィンドウは 1 つのタスクボタンにまとめられます。
gallery-type-mono = ~/projects/reika $ just test
gallery-icons = アイコン

## The panel and the lock (--panel, --lock)

gallery-panel-menu = パネル
gallery-panel-top = 上に移動
gallery-panel-bottom = 下に移動
gallery-panel-hide = 2 秒間隠す
gallery-panel-lock = 画面をロック
gallery-panel-search = アプリと設定を検索
gallery-lock-title = ロック中
gallery-lock-password = パスワード
gallery-lock-hint = 何を入力しても解除されます（ギャラリーのロックです）。

## パネルのトレイ（--tray、--tray-bus）

gallery-tray-loading = 読み込み中…
gallery-tray-not-responding = { $name } は応答していません
gallery-tray-menu-not-responding = 応答なし
gallery-tray-menu-broken = このメニューは表示できません
gallery-tray-menu-empty = 項目なし
