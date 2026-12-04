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

## Pages and switches

gallery-page-controls = Controls
gallery-page-fields = Fields and choices
gallery-page-menus = Menus and popups
gallery-page-text = Text and icons
gallery-page-language = Language
gallery-theme = Theme
gallery-theme-night = Night
gallery-theme-smog = Smog

## Controls

gallery-buttons = Buttons
gallery-button-apply = Apply
gallery-button-cancel = Cancel
gallery-button-details = Details
gallery-button-shut-down = Shut down
gallery-button-lock = Lock
gallery-button-unavailable = Unavailable
gallery-toggles = Switches
gallery-toggle-group = Group windows
gallery-toggle-labels = Show labels
gallery-segmented = Panel position
gallery-position-bottom = Bottom
gallery-position-top = Top
gallery-position-left = Left
gallery-position-right = Right
gallery-sliders = Levels
gallery-volume = Volume
gallery-microphone = Microphone
gallery-muted = Muted
# $value: a level from 0 to 100.
gallery-percent = { $value }%

## Fields and choices

gallery-text-fields = Text fields
gallery-device-name = Device name
gallery-device-name-hint = Shown to other devices on the network.
gallery-search = Search
gallery-search-placeholder = Search apps and settings
gallery-command = Command
gallery-locked = Locked
gallery-select = Time zone
gallery-zone-new-york = New York
gallery-zone-london = London
gallery-zone-berlin = Berlin
gallery-zone-tokyo = Tokyo
gallery-zone-sydney = Sydney
gallery-zone-honolulu = Honolulu
gallery-output = Output
gallery-output-speakers = Speakers
gallery-output-speakers-detail = Built-in audio
gallery-output-headphones = Headphones
gallery-output-headphones-detail = Front jack
gallery-output-hdmi = HDMI-A-1
gallery-output-hdmi-detail = Monitor speakers

## Menus and popups

gallery-menu-new-window = New window
gallery-menu-open = Open…
gallery-menu-recent = Recent
gallery-menu-recent-notes = Notes
gallery-menu-recent-plans = Plans
gallery-menu-show-hidden = Show hidden files
gallery-menu-view = View
gallery-menu-view-list = List
gallery-menu-view-grid = Grid
gallery-menu-quit = Quit
gallery-menu-edit = Edit
    .accesskey = E
gallery-context = Right-click for a menu
gallery-tooltip = Point here for a tooltip
gallery-tooltip-text = Tooltips use the menu card's look.
gallery-applet-audio = Audio
gallery-applet-settings = Audio settings
gallery-applet-footer = Changes apply at once.
gallery-dialog-keep = Keep these display settings?
gallery-dialog-keep-body = The display goes back to its old settings in 15 seconds.
gallery-dialog-revert = Revert
gallery-dialog-keep-changes = Keep changes
gallery-dialog-delete = Delete 3 files?
gallery-dialog-delete-body = They cannot be restored.
gallery-dialog-delete-confirm = Delete
gallery-dialog-keep-editing = Keep editing

## Text and icons

gallery-type-display = Good evening
gallery-type-title = Window behavior
gallery-type-heading = Panel and taskbar
gallery-type-label = Favorites
gallery-type-body = Windows of the same program share one task button.
gallery-type-mono = ~/projects/reika $ just test
gallery-icons = Icons

## The panel and the lock (--panel, --lock)

gallery-panel-menu = Panel
gallery-panel-top = Move to the top
gallery-panel-bottom = Move to the bottom
gallery-panel-hide = Hide for two seconds
gallery-panel-lock = Lock the screen
gallery-panel-search = Search apps and settings
gallery-lock-title = Locked
gallery-lock-password = Password
gallery-lock-hint = Any text unlocks: this is the gallery's lock.

## The tray on the panel (--tray, --tray-bus)

gallery-tray-loading = Loading…
# $name: the tray item's name, as its program gives it.
gallery-tray-not-responding = { $name } is not responding
gallery-tray-menu-not-responding = Not responding
gallery-tray-menu-broken = This menu cannot be shown
gallery-tray-menu-empty = No entries
