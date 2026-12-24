<div align="center">

<img src="docs/images/logo.png" alt="Belie's icon" width="88">

# Belie

### Your whole Windows desktop, your way.

Wallpaper profiles, a top bar you restyle with CSS, workspaces, desktop widgets<br>
and a lock screen, in one small app that lives in the tray.

<br>

<a href="https://github.com/el-rato/Belie/releases/latest/download/Belie-win-Setup.exe"><img src="https://img.shields.io/badge/Download_for_Windows-79d5c8?style=for-the-badge&labelColor=79d5c8" alt="Download for Windows" height="38"></a>

<sub>
<a href="https://github.com/el-rato/Belie/releases/latest"><img src="https://img.shields.io/github/v/release/el-rato/Belie?style=flat-square&label=latest&labelColor=1c2128&color=79d5c8" alt="Latest release"></a>
<img src="https://img.shields.io/badge/Windows-10_%7C_11-4c8bf5?style=flat-square&labelColor=1c2128" alt="Windows 10 and 11">
<img src="https://img.shields.io/badge/.NET-8-8a6cf0?style=flat-square&labelColor=1c2128" alt=".NET 8">
<a href="https://github.com/el-rato/Belie/releases"><img src="https://img.shields.io/github/downloads/el-rato/Belie/total?style=flat-square&label=downloads&labelColor=1c2128&color=e0a36c" alt="Downloads"></a>
</sub>

<br><br>

<img src="docs/images/hero.jpg" alt="A desktop with Belie's island bar, a script clock, system gauges and a music player" width="100%">

<p>
  <a href="#a-bar-you-can-rice">Top bar</a> &nbsp;·&nbsp;
  <a href="#workspaces">Workspaces</a> &nbsp;·&nbsp;
  <a href="#a-lock-screen-of-your-own">Lock screen</a> &nbsp;·&nbsp;
  <a href="#wallpaper-switcher">Switcher</a> &nbsp;·&nbsp;
  <a href="#widgets">Widgets</a> &nbsp;·&nbsp;
  <a href="#profiles">Profiles</a> &nbsp;·&nbsp;
  <a href="#install">Install</a> &nbsp;·&nbsp;
  <a href="#about">About</a>
</p>

</div>

> [!TIP]
> **New in 5.2: a lock screen of your own.** Eleven styles over your wallpaper, in its colors, with your Windows password or one just for Belie. [Read the patch notes](CHANGELOG.md).

<br>

<table>
  <tr>
    <td width="33%" valign="top">
      <h3>🎨 Rice the bar</h3>
      Eight looks, twenty modules and a stylesheet in the CSS that Waybar users know.
    </td>
    <td width="33%" valign="top">
      <h3>🗂️ Workspaces</h3>
      Per monitor, with previews, and apps that remember where they open.
    </td>
    <td width="33%" valign="top">
      <h3>🔒 Lock screen</h3>
      A clock over your wallpaper when you step away, in the style you like.
    </td>
  </tr>
  <tr>
    <td width="33%" valign="top">
      <h3>🖼️ Profiles</h3>
      Wallpapers that change by schedule, by battery, by app or by hand.
    </td>
    <td width="33%" valign="top">
      <h3>✨ Transitions</h3>
      The new wallpaper spreads out from the subject of the picture.
    </td>
    <td width="33%" valign="top">
      <h3>🧩 Widgets</h3>
      Clocks, music players, visualizers, weather, notes and more.
    </td>
  </tr>
</table>

<br>

## A bar you can rice

Pick one of eight looks and make it yours. Every module, part and workspace dot can be restyled, colors can follow the wallpaper, and your look can be shared as a single file.

<img src="docs/images/bar-looks.png" alt="Eight bar looks: Island, Notch, Mocha pills, Blocks, Glass, Terminal, Minimal and Neon" width="100%">

- **Out of the way when you work.** The bar draws over your windows and slides away while one is under it. Rest the pointer at the top edge to bring it back, or give it its own strip like the taskbar.
- **An island that grows** to show a new track, the volume or the workspace.
- **25 kinds of module:** workspaces, window title, clock, media, visualizer, CPU, memory, disk, network, volume, battery, weather, screen time, a focus timer, a system panel, launchers, your own text and scripts, and more.
- **Ready-made looks and a config file for every module,** with everything it can show and do in plain `key = value` lines.
- **A live stylesheet.** The bar follows as you type, or as you save the file in any editor.
- **Clicks and scrolls** on any module can run a command or a Belie action, such as `belie:wallpapers` or `belie:next-track`.

<table>
  <tr>
    <td width="50%"><img src="docs/images/settings-looks.png" alt="Choosing a look"></td>
    <td width="50%"><img src="docs/images/settings-stylesheet.png" alt="Editing the bar's stylesheet"></td>
  </tr>
  <tr>
    <td align="center"><sub>Looks</sub></td>
    <td align="center"><sub>Stylesheet</sub></td>
  </tr>
</table>

```css
@define-color rose #e0645c;

.left, .center, .right { background: transparent; padding: 0 6px; }

#island { background: #0c0d10; height: 28px; font-weight: bold; }
#volume icon { color: @rose; }
#workspaces button.active { background: @accent; min-width: 22px; }
```

## Workspaces

Every monitor gets its own set of workspaces. Windows on the others are hidden and leave the taskbar until you return, and switching slides or fades between them.

| Keys | What they do |
| --- | --- |
| <kbd>Alt</kbd> + <kbd>1</kbd>–<kbd>9</kbd> | Open a workspace |
| <kbd>Alt</kbd> + <kbd>Shift</kbd> + <kbd>1</kbd>–<kbd>9</kbd> | Send the window there |

- **Apps remember their workspace.** Send a window somewhere once, and its app opens there from then on.
- **Previews.** Hover a workspace on the bar to see how you left it.
- **Popouts stay with you.** Picture-in-picture videos, mini players and calls show on every workspace.
- **A profile per workspace.** Opening a workspace can change the wallpaper with it.

## A lock screen of your own

When you step away, or press <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>L</kbd>, a clock comes up over your wallpaper in its colors. It follows the wallpaper as it changes, even while you are away.

<img src="docs/images/lock-washi.jpg" alt="The Washi lock screen: a thin Mincho clock inside a brush circle, the date in Japanese down the right edge and a small seal" width="100%">

<img src="docs/images/lock-styles.jpg" alt="Eight more lock screen styles: Hyprlock, Bento, Anime, Glass, Terminal, Neon, Analog and Stacked" width="100%">

- **Eleven styles,** from Hyprlock and Terminal to Bento's tiles, Anime's falling petals and Washi's brush circle.
- **With or without a password.** Use your Windows password so you sign in once, or set one just for Belie. Forget it, and the recovery code you saved gets you back in.
- **Cool while you're away.** Music pauses, the screen goes dark after a minute, and your apps rest in Windows' efficiency mode.
- **The same picture on the Windows lock screen,** so one gives way to the other without a jump.

## Wallpaper switcher

Press <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>W</kbd> to go through the wallpapers of the profile you are on. The slideshow carries on from the one you pick.

<table>
  <tr>
    <td width="33%"><img src="docs/images/switcher-carousel.jpg" alt="Carousel layout"></td>
    <td width="33%"><img src="docs/images/switcher-filmstrip.jpg" alt="Filmstrip layout"></td>
    <td width="33%"><img src="docs/images/switcher-grid.jpg" alt="Grid layout"></td>
  </tr>
  <tr>
    <td align="center"><sub>Carousel</sub></td>
    <td align="center"><sub>Filmstrip</sub></td>
    <td align="center"><sub>Grid</sub></td>
  </tr>
</table>

Move with the arrow keys or the wheel, <kbd>Enter</kbd> to choose, <kbd>Tab</kbd> for another profile and <kbd>Esc</kbd> to leave. <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>PageDown</kbd> / <kbd>PageUp</kbd> step through wallpapers without opening it.

## Transitions

When the new picture has a clear subject, Belie dims the old wallpaper, outlines the subject over it and lets the new one spread from there. Or pick pixel colonies, grow, wipe, blinds, spiral or fade, or one of the transitions your graphics card draws: warps, break-ups, sand, layers and short 3D scenes. Pick several and one plays at random each time, with a set of its own for any profile.

<img src="docs/images/transition.gif" alt="A planet is outlined over the old wallpaper, then the new wallpaper spreads out from it" width="100%">

## Widgets

Put widgets on the desktop and drag them where they belong. Each wallpaper can keep its own spots for them.

<img src="docs/images/widgets.jpg" alt="Music players, weather, calendar, system readings, a focus timer and a checklist on a desktop" width="100%">

| | |
| --- | --- |
| **Clocks** | Ten designs, from script to terminal |
| **Music** | Nine players, including a turning record, a progress ring and a slim capsule |
| **Visualizers** | Eight styles that react to what your PC is playing |
| **Everyday** | System readings, weather, calendar, checklist, focus timer and notes |

## Profiles

A profile is a set of wallpapers with a fit, a slideshow and rules. Pictures, folders, videos and GIFs all work.

<img src="docs/images/profiles.png" alt="A profile called Evening, with its wallpapers" width="100%">

- Switch **by hand**, with a **shortcut**, on a **schedule**, or when something **happens**: on battery, idle, or when a program starts.
- **Live wallpapers** from videos and GIFs, behind your desktop icons, with no other app needed.
- **Discover** finds wallpapers on Wallhaven, with a content filter.
- **13 themes** for the app itself, or write your own.

## Install

<a href="https://github.com/el-rato/Belie/releases/latest/download/Belie-win-Setup.exe"><b>Download the installer</b></a> and run it. For a portable copy, extract the whole `Belie-win-Portable.zip` from the [latest release](https://github.com/el-rato/Belie/releases/latest).

Already using Belie? Open **Settings → App updates → Check for updates**, then **Update and restart**. Your profiles and settings stay.

> [!NOTE]
> Windows SmartScreen may say "Windows protected your PC", because the app is not code-signed. Choose **More info → Run anyway**.

**Getting started**

1. **Profiles:** add a folder of pictures and press **Apply to desktop**.
2. **Top bar:** turn on **Show the top bar**, then pick a look.
3. **Workspaces:** turn on **Use workspaces**, with or without the bar.
4. **Widgets:** press **Add widget**, then **Browse the gallery**.
5. **Lock screen:** open **More → Lock screen** and pick a style.

Closing the window leaves Belie in the tray. Right-click its icon and choose **Exit** to quit.

## Privacy

Your settings stay on your PC, in `%AppData%\Belie`. Sound for visualizers is analyzed in memory and thrown away. Screen time keeps only app names and seconds, on this PC, and only while its module is on the bar. Belie goes online only for updates (GitHub), Discover (Wallhaven) and the weather, when you use them. Passwords for the lock screen are never stored, only salted hashes of them. A look from someone else can contain commands, so Belie shows them and asks before using them.

## About

Belie started as a way to change wallpapers by time of day, and grew into everything a Windows desktop needs to feel like your own: the bar, the workspaces, the widgets and now the lock screen. It is for people who like the riced desktops on Linux and want that on the PC they already have, without a pile of separate tools.

It is made by [el-rato](https://github.com/el-rato) and is free to download. Ideas and bug reports are welcome in [Issues](https://github.com/el-rato/Belie/issues). The app has its own About page too: the gear button, then **About Belie**.

## Build it yourself

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
dotnet build -c Debug
dotnet test WallpaperProfiles.Tests\WallpaperProfiles.Tests.csproj
```

The [codebase guide](docs/CODEBASE_GUIDE.md) explains how the source is laid out, and the [user guide](docs/USER_GUIDE.md) covers releases, the command line, where data is kept and troubleshooting.

<br>

<div align="center">
<sub>The wallpapers in these pictures were drawn for this page. The music and readings are samples.<br>
Washi's clock uses <a href="Fonts/OFL-NotoSerifJP.txt">Noto Serif JP</a>, under the SIL Open Font License. Many graphics-card transitions follow <a href="THIRD-PARTY-NOTICES.md">skwd-paper, gl-transitions and three.js</a>, under the MIT License.</sub>
</div>
