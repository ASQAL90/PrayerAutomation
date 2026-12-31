# Ayo Jama'ah!

[Bahasa Indonesia](README.md) | **English**

[![Latest release](https://img.shields.io/github/v/release/asqal90/PrayerAutomation?label=latest%20release)](https://github.com/asqal90/PrayerAutomation/releases/latest)
[![Download](https://img.shields.io/badge/download-Windows%2010%2F11-0078D6?logo=windows&logoColor=white)](https://asqal90.github.io/PrayerAutomation/en/#pasang)
[![App package downloads](https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/ASQAL90/PrayerAutomation/badges/app-downloads-en.json&cacheSeconds=3600)](https://github.com/asqal90/PrayerAutomation/releases)
[![Website](https://img.shields.io/badge/website-asqal90.github.io%2FPrayerAutomation-0e9f6e)](https://asqal90.github.io/PrayerAutomation/en/)
[![License](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows-0078D6?logo=windows&logoColor=white)](https://github.com/asqal90/PrayerAutomation/releases)

A Windows prayer reminder app with one goal: make you **stop working** when prayer time arrives. A notification appears before prayer time, then the PC/laptop is locked temporarily so you head to the mosque instead of postponing.

## Why I built this

I built it out of frustration at the office. My phone already had a prayer reminder app, but I kept dismissing the alarm, postponing, and missing the congregation at the office mosque.

Every prayer reminder app I found online only played the adhan and did not really interrupt work. I did not need the adhan; I needed to be forced to stop.

So I built my own: a notification before prayer time, then the Windows screen locks temporarily. Leave worldly matters and head to the mosque.

## How it works

- A reminder appears before prayer time (text only, no sound/adhan). Then Windows locks temporarily so you really stop working.
- Prayer times are calculated locally without internet, with calculation method choices, minute corrections, and elevation (m).
- Gregorian and Hijri calendars, a Today overview tab, desktop widget, taskbar panel, and additional reminders (sunnah fasting, holidays, no-fasting days, morning/evening dhikr).
- **Indonesian and English** switch instantly from the flag button in the title bar without a restart; more language packs can be downloaded and managed inside the app.
- **Themes follow the operating system:** Windows Classic with a Windows 98 SE look, Windows XP Luna, macOS, Linux Adwaita, Nord, Dracula, Light, and Dark. Reminder popups, the lock-screen image preview window, and the tray menu follow the global theme.
- **Configurable widget colors** through an overlay with Full/Compact/Detailed previews for desktop and taskbar: text and background colors, brightness, opacity, Acrylic/blur or transparent effects, and a **full-screen color eyedropper**.
- **The taskbar panel** can embed inside the Explorer taskbar or use a temporary overlay, with semantic placement that avoids app buttons, the clock, tray, and the weather widget.
- Location can be entered manually, picked from offline data, estimated from the network, or detected via Windows Location Services; the map shows a red pin, local search, and toggleable OpenStreetMap tiles.
- Check for updates from the tray menu or Additional settings. Displayed schedules are calculated by the app, not official announcements.

## How to use

1. If you are not sure which file to pick, use the universal installer under Download: one file covers 64-bit and 32-bit Windows. The portable ZIP is only for running the app without installing it.
2. Run the installer, follow the steps, then open Settings and verify your location, time zone, and calculation method.
3. Set language, theme, widgets, and reminders as needed, then save.
4. When prayer time arrives, leave the screen and head to the mosque.

## Screenshots

Ayo Jama'ah! 3.0.0 screenshots on Windows 11 (Jakarta location, Spotlight wallpaper, clean desktop without other windows):

| | |
|---|---|
| ![Ayo Jama'ah! home page with today's prayer schedule, Hijri date, and today's observances](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-halaman-depan.webp) | ![Ayo Jama'ah! home page in English](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-halaman-depan-en.webp) |
| **Home page.** Today's prayer schedule, Hijri date, weekend marker, and today's major holidays or calendar markers. | **Home page (English).** All interface text follows the active language; switching applies immediately without restart. |
| ![Overview tab screenshot on 25 December 2026 with Christmas and Ayyamul Bidh information](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-ringkasan-hari-besar.webp) | ![Language menu in the title bar with Indonesian and English flags](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-menu-bahasa.webp) |
| **Holiday overview.** Actual Overview tab screenshot: date, observance info (Christmas; Ayyamul Bidh), prayer schedule, calculation standard, and app status. | **Language menu.** The active-language flag in the title bar opens the language list, download new packs, and manage installed languages. |
| ![Manage language packs dialog with Indonesian and English](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-kelola-bahasa.webp) | ![Gregorian calendar 2026 with Hijri dates and today's marker](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-kalender-masehi.webp) |
| **Manage language packs.** Indonesian and English are built in; other language packs are downloaded from the official catalog and verified with SHA-256. | **Gregorian calendar.** 2026 calendar with Hijri dates, holiday markers, and details for the selected date. |
| ![Hijri calendar 1448 H with today's marker](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-kalender-hijriah.webp) | ![Morning dhikr with Arabic text, Latin transliteration, and meaning](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-dzikir-pagi.webp) |
| **Hijri calendar.** 1448 H calendar with holiday markers, no-fasting days, and month selection. | **Morning dhikr.** Arabic text and Latin transliteration stay unchanged; meanings and titles follow the active language. |
| ![Evening dhikr with Arabic text and translation](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-dzikir-petang.webp) | ![Daily supplications with Arabic text and meaning](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-kumpulan-doa.webp) |
| **Evening dhikr.** Evening dhikr list with meanings in the active language and configurable reminders. | **Supplication collection.** Daily supplications from authoritative sources with search, meanings, and source credits. |
| ![Location settings, coordinates, elevation, time zone, and calculation method](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-pengaturan-lokasi.webp) | ![Map picker with red pin and local search](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-peta.webp) |
| **Location settings.** Location name, coordinates, elevation, time zone, and calculation method. | **Pick a location on the map.** Red pin, local search, and toggleable OpenStreetMap tiles. |
| ![Hijri date offset control next to the date on today's prayer estimate card](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-koreksi-kalender.webp) | ![List of eight app color themes](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-tema-warna.webp) |
| **Hijri calendar correction.** The Shift Hijri date control sits next to the Hijri date; shown here shifted by one day. | **Color themes.** Eight themes: Light, Dark, Windows Classic, Windows XP Luna, macOS, Linux Adwaita, Nord, and Dracula. |
| ![Desktop and taskbar widget theme settings](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-tema-widget.webp) | ![Desktop widget color overlay with Full preview](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-overlay-warna-desktop-lengkap.webp) |
| **Theme and widgets.** Widget mode, motion, position, opacity, and widget color settings buttons. | **Desktop color overlay (Full).** Live preview of the Full desktop widget with palette, brightness, opacity, and background effect. |
| ![Desktop widget color overlay with Compact preview](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-overlay-warna-desktop-ringkas.webp) | ![Desktop widget color overlay with Detailed preview](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-overlay-warna-desktop-rinci.webp) |
| **Desktop color overlay (Compact).** Compact preview sharing the same text, background, opacity, and effect settings. | **Desktop color overlay (Detailed).** Detailed preview to check text and background colors before saving. |
| ![Taskbar widget color overlay](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-overlay-warna-taskbar.webp) | ![Full-screen color eyedropper with magnifier and hex code](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-ambil-warna.webp) |
| **Taskbar color overlay.** The taskbar flow has its own taskbar panel preview with separate text and background targets. | **Full-screen color eyedropper.** Left-click picks a color for the target; Esc, right-click, or closing the picker cancels. |
| ![Prayer-time and additional reminder settings](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-pengingat.webp) | ![Prayer reminder popup sample at the corner of the screen](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-pengingat-popup.webp) |
| **Prayer-time reminders.** Silent text reminders, additional reminders, and popup preview. | **Reminder popup.** The reminder appears at the bottom-right corner, text only, and closes itself after 12 seconds. |
| ![Sunnah fasting additional reminder popup (Monday fast) at the bottom-right corner](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-pengingat-puasa-sunnah.webp) | ![Public holiday additional reminder popup (New Year's Day) at the bottom-right corner](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-pengingat-hari-besar.webp) |
| **Sunnah fasting reminder.** Additional reminder for sunnah fasting (example: Monday fast). The themed header, Tutup stops it for today, and Ingatkan lagi repeats it according to settings. | **Holiday reminder.** Reminders for public holidays, Eid, Islamic observances, or no-fasting days use the same themed card; example: New Year's Day. |
| ![Additional settings including lock screen and updates](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-pengaturan-tambahan.webp) | ![Temporary prayer lock-screen image preview and display duration](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-gambar-sholat.webp) |
| **Additional settings.** Lock-screen options, automatic updates, and other advanced settings. | **Prayer lock-screen image.** Temporary image preview and display duration; title and notice follow the active language. |
| ![Storage diagnostics, cache and log sizes, and diagnostics export](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-diagnostik.webp) | ![Fix lock-screen mode window with Picture, Slideshow, and Spotlight guidance](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-perbaiki-mode.webp) |
| **Storage diagnostics.** Cache and log sizes, diagnostics export, and history cleanup. | **Fix lock-screen mode.** Picture, Slideshow, and Spotlight guidance with per-step status. |
| ![Lock-screen image history dialog with ten slots A to G, O, P, and Z](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-riwayat-layar-kunci.webp) | ![Unsaved changes dialog with Save, Discard changes, and Keep editing](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-perubahan-belum-disimpan.webp) |
| **Lock-screen image history.** Ten slots A to G, O, P, and Z; policy slot P is read-only. | **Unsaved changes.** Unsaved drafts are confirmed before the window closes or minimizes. |
| ![Light theme on the Settings page](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-tema-light.webp) | ![Dark theme on the Settings page](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-tema-dark.webp) |
| **Light theme.** Light theme: minimalist, bright, and familiar. | **Dark theme.** Dark theme: minimalist with readable light accents. |
| ![Windows Classic theme with the Windows 98 SE look: gray surfaces, gradient title bar, and four-color 3D bevels](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-tema-classic.webp) | ![Windows XP Luna theme with cream buttons, green checkbox, blue scrollbar, and rounded top corners](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-tema-xp.webp) |
| **Windows Classic (Windows 98 SE).** Gray #C0C0C0 dialog/card background, #000080 → #1084D0 gradient title bar, four-color bevels, sunken pressed buttons, selected tab merging into the panel, gray menus, square white checkboxes, and square windows. | **Windows XP Luna.** Luna gradients, cream default button with blue border, orange hover, orange line only on the selected/hovered tab, green checkbox, blue scrollbar, and rounded top corners. |
| ![macOS theme with a red close button on the left, language button on the left, and centered app name](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-tema-macos.webp) | ![Linux Adwaita theme with a white headerbar, flat buttons, and 15 px rounded window corners](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-tema-adwaita.webp) |
| **macOS.** Plain 18 px red round close button on the left that reveals a crisp thin dark × glyph on hover, language button on the left, app name centered in the title bar, gradient push buttons, white circular slider thumbs, rounded inputs, and 10 px rounded window corners. | **Linux Adwaita.** Official Adwaita palette, white headerbar, flat buttons, tab with bottom accent line, rounded inputs, and 15 px rounded window corners. |
| ![Nord theme with flat dark controls](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-tema-nord.webp) | ![Dracula theme with flat dark controls and purple accents](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-tema-dracula.webp) |
| **Nord.** Calm Nord palette with flat dark controls and square window corners. | **Dracula.** Dracula palette with purple accent and square window corners. |
| ![Full desktop widget over a scenic Spotlight wallpaper](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-widget-desktop-lengkap.webp) | ![Compact desktop widget over a scenic Spotlight wallpaper](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-widget-desktop-ringkas.webp) |
| **Desktop widget (Full).** Transparent prayer schedule widget on the desktop with configurable background. | **Desktop widget (Compact).** Compact mode shows the next prayer's key information. |
| ![Detailed desktop widget over a scenic Spotlight wallpaper](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-widget-desktop-rinci.webp) | ![Next prayer summary on the Windows 11 taskbar](https://asqal90.github.io/PrayerAutomation/screenshot-3.0.0-taskbar-widget.webp) |
| **Desktop widget (Detailed).** Detailed mode shows the full schedule and countdown. | **Taskbar schedule.** Next prayer time summary on the Windows 11 taskbar. |

A few minutes before prayer time, a reminder appears at the bottom-right corner. Text only, silent, and it closes itself after 12 seconds. Additional reminders (sunnah fasting, holidays, dhikr) use the same themed card with **Tutup** to stop it for today and **Ingatkan lagi** to repeat.

## Download

### v3.0.2 (latest stable)

This release removes internal documentation and development assets from the repository and source archives. Application behavior, installer, and data format remain the same as v3.0.1. Full details are in [`docs/release-notes/3.0.2.md`](docs/release-notes/3.0.2.md). The English changelog is in [`docs/CHANGELOG_EN.md`](docs/CHANGELOG_EN.md).

| File | Description |
|---|---|
| [AyoJamaah.Setup-3.0.2.exe](https://github.com/ASQAL90/PrayerAutomation/releases/download/v3.0.2/AyoJamaah.Setup-3.0.2.exe) | Universal installer (x64 + x86) |
| [AyoJamaah.Setup-3.0.2-x64.exe](https://github.com/ASQAL90/PrayerAutomation/releases/download/v3.0.2/AyoJamaah.Setup-3.0.2-x64.exe) | x64 installer |
| [AyoJamaah.Setup-3.0.2-x86.exe](https://github.com/ASQAL90/PrayerAutomation/releases/download/v3.0.2/AyoJamaah.Setup-3.0.2-x86.exe) | x86 (32-bit) installer |
| [AyoJamaah-win-x64.zip](https://github.com/ASQAL90/PrayerAutomation/releases/download/v3.0.2/AyoJamaah-win-x64.zip) | Portable x64 |
| [AyoJamaah-win-x86.zip](https://github.com/ASQAL90/PrayerAutomation/releases/download/v3.0.2/AyoJamaah-win-x86.zip) | Portable x86 (32-bit) |
| [SHA256SUMS.txt](https://github.com/ASQAL90/PrayerAutomation/releases/download/v3.0.2/SHA256SUMS.txt) | SHA-256 checksums for all files |

Delta update assets (`AyoJamaah-update-3.0.2-*.json`, `.sig`, and `AyoJamaah-delta-3.0.2-*.zip`) are also attached to the [v3.0.2 release](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v3.0.2) for automatic updates.

Installers and portable builds are not code-signed yet, so SmartScreen may warn on first launch. Choose **More info**, then **Run anyway** (on Indonesian Windows: **Info selengkapnya**, then **Jalankan saja**). Full steps are in the [install section of the site](https://asqal90.github.io/PrayerAutomation/en/#pasang). If something goes wrong, see the [Ayo Jama'ah! troubleshooting guide](https://asqal90.github.io/PrayerAutomation/en/guide.html).

## License

MIT, see [LICENSE](LICENSE). Third-party components follow their own licenses (GeoTimeZone, ODbL for boundary data, TimeZoneConverter, GeoNames CC BY 4.0, .NET 10 runtime).

## Translations

Ayo Jama'ah! 3.0.2 ships Indonesian and English in the app and installer. Additional language packs can be downloaded from the flag menu in the title bar. Contribution guides are in [docs/TRANSLATION_ID.md](docs/TRANSLATION_ID.md) and [docs/TRANSLATION_EN.md](docs/TRANSLATION_EN.md), and the pack template is in [docs/translations/template/](docs/translations/template/).

To validate a pack before submitting it, run:

```bash
dotnet run --project tests/LocalizationSmoke -c Release -- --check-pack <folder>
```

## Documentation

- [Official website (Indonesian)](https://asqal90.github.io/PrayerAutomation/) · [English](https://asqal90.github.io/PrayerAutomation/en/)
- [Changelog (English)](docs/CHANGELOG_EN.md) · [Riwayat perubahan (Indonesia)](docs/CHANGELOG.md)
- [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md)
