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
