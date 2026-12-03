# SPDX-FileCopyrightText: 2026 ReikaDE contributors
# SPDX-License-Identifier: MIT

# The gallery's text. The source language: every message is here first.

gallery-title = Reika Gallery

# $period: morning, afternoon, or evening. $name: the user's name.
gallery-greeting = Good { $period ->
        [morning] morning
        [afternoon] afternoon
       *[evening] evening
    }, { $name }.

# $used and $total: numbers, written in the language's style.
gallery-storage = { $used } of { $total } GB used

gallery-files = { $count ->
        [0] No files
        [one] One file
       *[other] { $count } files
    }

# $date: today's date, in the language's long form.
gallery-today = Today is { $date }.

gallery-file-menu = File
    .accesskey = F

gallery-language = Language
# Language names are written in their own language, in every catalog.
gallery-language-english = English
gallery-language-japanese = 日本語
gallery-language-pseudo = Pseudo
