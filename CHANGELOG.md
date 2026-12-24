# Belie patch notes

## [5.5.1] - 2026-12-25 - Widgets carry on when the sound fails

### Fixed

- **An error from Windows sound no longer disturbs your widgets.** The music visualizer could show *Object reference not set to an instance of an object* and hold up the other widgets. Its bars now stay flat until the sound is back, and it tries again every few seconds.

### Changed

- **Belie's log says where an error happened,** so problems are easier to trace.

Read these notes offline at **Settings → App updates → What’s new**.

## [5.5.0] - 2026-12-24 - Ready-made looks and a config file for each module and the bar

### Added

- **Ready-made looks for each module.** Click a module under **Top bar → Modules** and pick a look made for it: a ring for the processor or screen time, a digital clock, a black notch for Pulse, a keycap for the keyboard layout. Each is shown as a picture on your own bar.
- **A config file for each module.** *Open the config file* opens a small text file with everything that module can show and do: sizes in px, colors, fonts, what it shows, limits and clicks. Every line says what it means and what it takes. The bar follows when you save it, and Belie names any line it does not understand.

### Changed

- **The Style tab works the same way.** Pick a shape, a text and colors from pictures of the bar, and mix them as you like. Height, margins and other sizes, position, hiding, font, colors and the styles of the left, center and right parts are in one config file for the whole bar.
- **One place to change a module.** The sliders, lists and boxes on the module pages are gone, because the config file does all of it. A look you pick is written into the file, and your own notes in it stay. Everything you had chosen is kept: it is filled in when the file is made, and a look of your own shows as *Yours* beside the ready-made ones.
- **Weather's location is a button** on its page, since it is a permission. The place itself is in the config file.

Read these notes offline at **Settings → App updates → What’s new**.

## [5.4.0] - 2026-12-24 - Settings that fit each module

### Added

- **Every module on the top bar has its own settings.** Under **Top bar → Modules**, click a module for what it can really do, instead of the same list of boxes everywhere. Some of what is new:
  - **Processor, Memory and Disk** can show a ring or a line, and turn red from a level you choose. Memory and Disk can count in GB, used or free, and Disk can watch another drive.
  - **Network** shows download, upload or both, in MB/s or Mbps, and can hide while nothing is moving.
  - **Battery** can show the time left, **Uptime** the day Windows started, and **Weather** the conditions, the place or what it feels like.
  - **Window title** can leave out the app's name, **Date** can add the week number, and **Music player** can leave out the artist or hide while paused.
  - **Volume** and **Wallpaper** let you choose what a click does; **Volume**, **System** and **Focus timer** how far a scroll goes; **Keep awake** can turn itself off after a while.
  - **Separator** can be a line, a dot or an empty space, and **Launcher** lets you choose an app instead of typing where it is.

### Changed

- **The screen time ring is easy to find.** Click **Screen time** under **Modules** and choose between pictures of the ring, the line and the number alone. It can also count down what is left of your daily limit.
- **Fewer tabs.** The settings from *Clock and music*, *Screen time* and *Pulse* moved into the modules they belong to. Your choices are kept.
- **Colors, fonts and clicks are folded away** below a module's own settings, and the click menus offer what fits the module first, such as Task Manager for the processor.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

## [5.3.1] - 2026-12-23 - Headphones connect while music plays

### Fixed

- **Headphones connect from the Bluetooth panel while the visualizer shows.** Connecting or disconnecting them could fail whenever another part of Belie, such as the music visualizer, was using the sound devices.
- **Belie stops asking for your location over and over.** When Windows could not tell where you are, the weather asked again every few seconds. It now waits two minutes between tries and keeps the last place it found; opening the weather settings still checks at once.
- **No stray asterisks in What's new.** Words meant to stand out are now in italics.

Read these notes offline at **Settings → App updates → What’s new**.

## [5.3.0] - 2026-12-23 - Transitions drawn by the graphics card

### Added

- **Four new square and whole-picture transitions:** Ink splash, Color match, Fade through color and Pixelate.
- **Nineteen transitions drawn by the graphics card,** in three new groups on **Settings → Transitions**: Warp (Crosswarp, Morph, Zoom blur and more), Break up (Glitch, Flying shards, Mosaic tumble and more) and Studio, five short 3D scenes such as Paper heart and Spinning slats, which take about 3 seconds. Without a usable graphics card these fade instead, and **Surprise me** leaves them out. Many follow liixini's skwd-paper; see THIRD-PARTY-NOTICES.md.
- **The wallpaper switcher as skwd-wall shows it.** **Fan** turns the whole screen into wedges of your wallpapers around a dial on the right, the chosen one wide; **Slices** puts them side by side as narrow slices, and the chosen one opens to its full width.
- **Several transitions at once, and a set for each profile.** Turn on *Pick several* under Transitions (or Ctrl+click) and one of them plays each time, at random. Choose a profile under *Choosing for* to give it a set of its own; profiles without one play the set chosen for every profile.
- **Picks play at once, and smoothly.** The switcher gets the transition ready while you look at a wallpaper, so it starts the moment you pick it instead of most of a second later; the switcher, its zoom and transitions drawn by the graphics card now keep up with a high refresh rate screen (about 140 frames a second on a 144 Hz one, from 40 to 70); compiled transition shaders are kept, so a transition never waits on compiling; and preparing a transition no longer waits while a subject is being cut out.
- **Screen time, like a phone's digital wellbeing.** Add **Screen time** to the top bar and it shows how long you have used the computer today, with a line or ring in your wallpaper's accent color that fills toward your daily limit and turns yellow, then red, near it. Click it for the last seven days, the apps you used most today, a heatmap of the hours you are at the computer and a calendar of the last half year. Set a daily limit and the look under **Settings → Top bar → Screen time**; Belie tells you once when you reach it. Only the app in front counts, not time away from the keys and mouse, and only app names and seconds are kept, on this computer, while the module is on the bar.
- **Keep awake and Keyboard for the top bar.** **Keep awake** stops the computer and screen sleeping until you click it again; **Keyboard** shows the layout you are typing with, and a click changes to the next one.
- **Focus timer for the top bar.** It counts down 25 minutes from a click, with a scroll to change how long.
- **A Bluetooth panel.** Open it from the arrow beside Bluetooth in the system panel for a round core that shows what is connected and turns Bluetooth on and off, with your paired devices circling it as cards. Click headphones, earbuds or a speaker to connect or disconnect them right there: the card glides into the core, rings ripple out while it connects, and the core pops when it has (or shakes and says why when it could not). Mice, keyboards and phones still open the Bluetooth settings, since Windows connects those itself.
- **A Wi-Fi panel.** Open it from the arrow beside Wi-Fi in the system panel for the network you are on in the middle, which leaves it with a click, and the networks in reach around it. Click one to join it, with the same connecting animation; Belie asks for the password when Windows does not know it. Wi-Fi turns on and off from the panel too.
- **A volume mixer.** Click **Volume** on the bar for the device you are listening on, with a big level, a mute button and a slider, and tabs for every playback device, every microphone and every app that is playing, each with a slider of its own. Click a device's name to switch to it. Right-click Volume to mute; scrolling on it shows the new level under the bar for a moment.
- **A system panel.** The new **System** module, put at the right end of the bar once, opens sliders for the volume and the screen's brightness, switches for Wi-Fi, Bluetooth, the microphone, sound, keep awake and focus (the arrow beside Wi-Fi, Bluetooth, the microphone or sound opens its own panel), and buttons to lock, sleep, sign out, restart and shut down; the last three ask for a second click. Scroll on it for the volume and right-click it to mute.
- **Buttons on the bar.** Volume, Keep awake and Focus timer are buttons of their own, filled with your accent while on; Keyboard is a quiet one, and Battery fills to its charge, turning yellow, then red, as it runs low.
- **Smooth live wallpapers, behind your icons.** Videos now play on the graphics card at their own frame rate instead of a few frames a second, and use far less of the processor. On Windows 11 24H2 and later they sit behind the desktop icons, which they used to cover. Where the graphics card cannot play a video, Belie plays it the old way.
- **The lock screen comes up at once.** With **Show after idle** set to **Keys only**, Belie keeps a lock screen ready in the background, so the keys show it right away instead of after a few seconds.
- **Screen time opens at once.** Its heatmaps are drawn in one go, so the panel opens in a tenth of the time, and a click that ends just off the module still counts.
- **Long menus scroll**, and the top bar's **Add** menu lists its modules in two columns, so the newest ones are no longer cut off at the bottom of the screen.
- **A bar that moves more smoothly.** Modules you can click lean toward the pointer and dip when pressed, and popups grow out of the bar and shrink back into it instead of fading in place.
- **Timed changes say why they played no transition.** The log now notes each transition the slideshow plays, or why it skipped one, such as a window covering the desktop.
- **A picked wallpaper zooms out of the switcher.** It grows from its card (or its wedge of the fan) to fill the screen and melts into its transition, which is already playing underneath.
- **Every transition from skwd-wall's previews,** each several effects in a row: **Drift** (grains gather in a drifting cloud and settle into the new picture), **Ink and tilt** (pen and ink draw the subject while the old picture tips back and shatters), **Grain sweep** (a band of grains, then a burst of static), **Blueprint** (orange construction lines, a block fill, then the subject and the rest), and **Layers** now opens with sparks along the lines.
- **A tidier Transitions page.** The preview and who you are choosing for sit side by side, the transitions are in groups that fold away, and the subject model has its own tab.
- **Picking a wallpaper in the switcher plays its transition,** above your windows, then fades away from them. Before, it was skipped whenever windows covered the desktop.
- **Layers,** a transition that draws the new wallpaper up the way an artist would: pencil lines, paper, ink, flat colour, then the picture.
- **Two more switcher layouts,** after skwd-wall's: Depth, where the cards go back into the distance, and Sandy, one large card over a strip. Pick one at **Settings → Wallpaper switcher → Layout**.

### Fixed

- **Belie stays out of the way of games.** A timed wallpaper change could play its transition in the middle of a game, when the game seemed gone for a moment. It now waits until you have really left the game, and prepares nothing before then. The top bar and desktop widgets also rest while a full-screen app covers them: no readings, music, sound or drawing until you come back.
- **The graphics card is really let go in the tray.** 5.2.7 meant to free it whenever no Belie window is open, so a laptop can change its graphics mode, but could keep holding it once its windows had closed. It now frees it every time.

### Removed

- **Fewer, more distinct choices.** The Shrink, Wave and Dissolve transitions and the Slanted switcher are gone, as they did much the same as Grow, Wipe, Pixel colonies and Slices. If you used one, Belie switches you to that one, and Fan is now the switcher you start with.

Read these notes offline at **Settings → App updates → What’s new**.

## [5.2.7] - 2026-12-15 - Room for your laptop's graphics switch

### Fixed

- **Your laptop can change graphics mode while Belie runs.** Once Belie had shown a window, it kept the built-in graphics chip busy until it quit, even sitting in the tray. That could stop a laptop's graphics switch, such as Lenovo Vantage's **GPU Working Mode** on **Auto**, from changing mode. Belie now lets go of the graphics card whenever none of its windows is open, and takes it back the moment one opens.

### Added

- **Turn off finding the subject.** BiRefNet, the optional model that finds the subject in your wallpapers, wakes your separate graphics card while it works. A new switch, **Cut out new wallpapers with BiRefNet** in **Settings → Transitions**, turns it off without deleting the download. Wallpapers already cut out keep their outline, and turning it back on cuts out the rest.

Read these notes offline at **Settings → App updates → What’s new**.

## [5.2.6] - 2026-12-14 - Keys only means keys only

### Fixed

- **The lock screen waits for your keys again.** With **Show after idle** set to **Keys only**, using the lock screen keys once could leave Windows showing the lock screen every time the computer sat idle, until Belie restarted. The keys now bring up the lock screen without changing Windows' screensaver setting, so it only appears when you ask for it.

Read these notes offline at **Settings → App updates → What’s new**.

## [5.2.5] - 2026-12-14 - Games keep their keys, and a quiet lock screen

### Added

- **Games get their keys back.** While a game or another full-screen app is in front, Belie lets go of its profile, wallpaper and workspace shortcuts, so keys like Ctrl+Alt+1 or Alt+2 reach the game. They work again as soon as you leave it. Turn this off with **Settings → Shortcuts → Pause in games**.
- **The lock screen keeps other apps quiet.** Calls, notifications and other sounds stay silent while it is up, and come back when it goes away. Apps you had muted yourself stay muted. Turn this off with **Silence other apps** on the lock screen's settings.
- **The lock screen follows your wallpaper's colors.** When a slideshow or a profile change brings a wallpaper with another accent, the lock screen fades over to its colors. It waits while you are typing your password.

### Fixed

- **Music you control on the lock screen stays the way you left it.** If you play, pause or skip from the lock screen, unlocking no longer starts again what was paused when it came up.
- **The lock screen keys work with the screensaver off.** Showing the lock screen now works with **Keys only** too.
- **A smoother lock screen.** Its glows no longer make the screen stutter on laptops with built-in graphics.
- **Apps are not left slowed down.** Unlocking while Belie was putting apps into efficiency mode now puts them straight back.

Read these notes offline at **Settings → App updates → What’s new**.

## [5.2.4] - 2026-12-10 - A top bar that keeps out of the way

### Fixed

- **Browser tabs are yours again.** The bar no longer slides down while you move along or click the tabs at the top of the screen. To bring it back over a full window, push the pointer to the very top and hold it still for a moment.
- **The bar no longer lingers over your apps.** A dialog in front of a maximized window, or a window that slides under the bar while the pointer is up there, now sends it out of the way, and it goes sooner after the pointer leaves it.
- **Full-screen apps get the whole screen at once.** The bar steps aside as soon as a game, a video or a browser in full screen covers its monitor, and stays away when you click over to another monitor. A picture-in-picture window floating over a game no longer brings it back.

Read these notes offline at **Settings → App updates → What’s new**.

## [5.2.3] - 2026-12-10 - Words in your wallpaper's color

### Changed

- **The lock screen's words take your wallpaper's color.** Every style now writes the clock, the date and the rest in a pale tint of the wallpaper's accent, lifted toward white so it always reads over the picture. Washi uses the color at full strength for its clock and its Japanese date. A text color you pick on the lock screen's settings still wins.

Read these notes offline at **Settings → App updates → What’s new**.

## [5.2.2] - 2026-12-10 - Washi, and a way back in

### Added

- **Washi, a minimal Japanese lock screen style.** A thin Mincho clock inside a brush circle, the date written down the right edge with a small seal, and everything else in one column on the left. It leaves your wallpaper almost sharp and takes its accent color from it. The Mincho is a cut-down Noto Serif JP that ships with Belie, so it looks the same on every PC.
- **A recovery code for the Belie password.** Setting a password now shows a code once, to write down. On the lock screen, **Forgot password?** takes the code instead, removes the password and lets you in. Like the password, only a salted hash of it is kept. A new code can be made at any time on the **Locking** tab.
- **About Belie,** in Settings: the version, where to get help, and the credits.

### Fixed

- **The lock screen no longer shows the wallpaper before the current one.** Locking right after a change shows the new wallpaper, and a slideshow or profile change while you are away fades in on the lock screen too.
- **The Windows lock screen picture** now updates when a wallpaper is replaced under the same file name.

Read these notes offline at **Settings → App updates → What’s new**.

## [5.2.0] - 2026-12-10 - A lock screen of your own

### Added

- **Belie's own lock screen.** Turn it on in **More → Lock screen**. It comes up after a few idle minutes, or at once with **Ctrl+Alt+L**, and takes its colors from your wallpaper.
- **Ten styles to pick from**, each shown live: Hyprlock, Stacked, Glass, Terminal, Wordmark, Analog, Neon, Minimal, and two new ones:
  - **Bento** puts everything in rounded tiles: a large clock, this month's calendar, weather, battery, what's playing, you, and the password.
  - **Anime** leaves your wallpaper sharp and adds a manga-style clock, the date written down the side in Japanese, drifting petals that blow about as you type, and a speech-bubble password field.
- **With or without a password.** Without a Windows password it is a privacy screen that any key clears. With **Belie password**, Belie asks for your Windows password itself, so you sign in only once. You can also set a password just for Belie; it is never stored, only a salted hash of it.
- **Smooth typing.** Each character pops in, deleting shrinks it away, and a soft cursor shows as soon as you click the field. The right password lights the field in your accent color, shows a check mark, and lifts the screen away as the wallpaper comes into focus.
- **The lines you want.** Show or hide your picture and name, a message, the weather, the battery and what's playing.
- **The same picture on the Windows lock screen**, so one gives way to the other without a jump.

### Keeping cool while you're away

- **Music and videos pause** when the lock screen comes up, and only what it paused plays again when you're back.
- **The screen goes dark after a minute** and stops drawing. A key or the mouse brings it back.
- **After 10 minutes locked, your apps go into Windows' efficiency mode**, and come out of it when you unlock. Windows' own programs are left alone.
- **Belie gives back memory** while the screen is locked.

All four can be turned off on the **Locking** tab.

### Good to know

- The Windows key, Alt+Tab and similar shortcuts are held back while the lock screen is up. Ctrl+Alt+Del and Win+L still belong to Windows.
- The Belie password keeps people out of your desktop, but it does not replace Windows sign-in. For real security, keep a Windows password too.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.
## [5.1.1] - 2026-12-08 - Shuffle in Discover

### Added

- **Shuffle in Discover.** A new **Shuffle** button shows a random mix of wallpapers from Wallhaven. Click it again for a new mix; **Load more** keeps going with the same one.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

## [5.1.0] - 2026-12-08 - A livelier island

### Added

- **The island does more.** It can show music controls with how far along the song is, the battery, Caps Lock and Num Lock, a new wallpaper, and new Windows notifications such as messages. You choose whether it shows what a notification says, and which apps stay off it.
- **Style the island your way.** Make it a floating pill or a notch joined to the edge of the screen, and pick its colors, roundness, height and font. The Notch rice now uses the notch shape.
- **Weather where you are.** Leave the place empty and Belie asks once whether it may use your rounded location for the weather.
- **A bin for wallpapers.** Drag a wallpaper out of a profile's row and drop it on the bin to remove it. Belie asks first, and Cancel is the default.
- **Weekly levels for the creature team.** Levels start over every Monday, and the team shows how many days are left. Levels follow the bar's accent color.

### Changed

- **Shorter settings pages.** Settings few people need are folded away, empty boxes show an example, and many fields offer choices instead of an empty box. The wheel scrolls the settings wherever the pointer is.
- **Discover remembers downloads.** A Wallhaven wallpaper you already downloaded shows as downloaded, and NSFW choices appear only once you have saved an API key.
- **The top bar of the main window** lets go of page names one at a time, least used first, so it never sits half empty.

### Fixed

- **Now playing stays put** when two players are going at once, and a song is no longer read again when Windows hands back the same player.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

## [5.0.0] - 2026-11-30 - Belie 5

Belie 5 brings together the new look and the new transitions from the 4.3 updates. If you already have 4.3.2, nothing else changes.

### Changed

- **A new look.** A glass main window, one bar along the top instead of the sidebar, a calmer overview and Discover in its own tab (4.3.0).
- **A clearer module editor** for the top bar, with grey examples in empty boxes and the everyday choices first (4.3.1).
- **The bar changes color with the transition.** When the bar takes its colors from the wallpaper, it keeps its old colors until the transition reaches it, then changes along the bar the way the new picture sweeps across the screen (4.3.2).

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

## [4.3.2] - 2026-11-30 - The bar changes color with the transition

### Changed

- **The bar's colors arrive with the new wallpaper.** When the bar takes its colors from the wallpaper, it used to switch as soon as a transition started. Now it keeps its old colors until the transition reaches it, then changes along the bar the same way the new picture sweeps across the screen. A fade changes the bar gently over the whole transition, and a bar at the bottom of the screen follows the bottom edge.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

## [4.3.1] - 2026-11-28 - A clearer module editor

### Changed

- **A clearer module editor.** Under **Top bar → Modules**, every empty box shows a grey example of what goes there, and empty color circles show the color the bar already uses. The everyday choices come first; the rest wait under **More style** and **Other clicks and scrolling**. The boxes line up, and the action menus have the app's rounded look.

### Fixed

- **The island clock follows the wallpaper.** When the bar takes its colors from the wallpaper, the clock now changes color with it too.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

## [4.3.0] - 2026-11-28 - A new look, and a livelier team

### Changed

- **A new look.** The main window is real glass: Windows blurs the desktop behind it, even when Belie is not in front. Choose **Off**, **Light** or **Strong** glass in Settings. Every screen has been restyled with rounded glass cards and pill buttons.
- **One bar instead of the sidebar.** Home, Profiles, Widgets and Library sit in a bar along the top, with Top bar, Workspaces, Transitions, Team and Switcher under **More**. Pills on the bar show the profile on your desktop, what automation is doing, and when an update is ready. Narrow windows keep the bar to icons.
- **A calmer overview.** It shows your desktop's wallpaper large, then your profiles, what comes next, and what happened recently.
- **Discover has its own tab,** with a full-width grid and a full-page viewer you can step through with the arrow keys.
- **Edit schedules and triggers in the profile,** on its **Automation** tab, instead of in a separate window. New profiles are made in place.
- **Mood is gone.** Accent colors, ambient sound and starter presets have been removed. Profiles that used them still load.

### Added

- **A launcher.** Press **Ctrl+Space** or **Ctrl+K** to jump to any page, profile or action by typing part of its name. On Profiles, **Ctrl+S** saves, **Ctrl+Enter** applies and **Ctrl+N** makes a new profile.
- **Your own themes.** Put a small `.json` file in the themes folder (**Settings → Open themes folder**) with a background, text and accent color, and Belie works out the rest. `_example.json` there shows how. Changes show up as you save the file, and Settings tells you if a file has a mistake.
- **Creatures that move their own way.** Ghosts float and sometimes vanish, dragons glide, birds fly and land to rest, electric types dart, small ones hop, heavy ones stomp, and bats such as Gliscor hang upside down beneath the bar. They move in the Team panel and on the bar too.
- **Creature powers that grow with level.** Dragons and fire types breathe fire, electric types throw forked lightning, ghosts throw shadow balls, ground types kick up sand, water types shoot an arcing jet, grass types throw a flurry of leaves, fliers blow a gust of wind, and fire types' tails burn. The higher the leader's level, the bigger the attacks. A creature pack can set a creature's `motion`, `mouth` and `tail`.

### Fixed

- **The walker stays out of your games.** The walking creature hides while a full-screen app or game is in front, and comes back after. With no window to stand on, it walks along Belie's bar instead of the taskbar.
- **The team grows for every account.** Some GitHub accounts show an empty contribution calendar although their commits are there. The team now counts those commits instead, so levels and the streak still grow.
- **Smoother glass.** Setting a still wallpaper no longer switches Belie to slower drawing, which made the window stutter.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained, and so is your team. Settings for Mood are dropped.

## [4.2.3] - 2026-11-27 - Hide widgets on one wallpaper

### Changed

- **Hide widgets on one wallpaper.** In the widget studio, pick a wallpaper under **Arrange on**, then use the eye on a widget to hide it on that wallpaper only, in that profile. It still shows on the profile's other wallpapers. **Hide widgets here** hides all of the profile's widgets on that wallpaper at once, and **Show widgets here** brings them back. With **Profile default** picked, the eye still hides a widget everywhere.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained, and so is your team.

## [4.2.2] - 2026-11-27 - Creature packs bring their own colors

### Changed

- **Packs can color their types.** A creature pack can now give each of its types a color, and the team on the top bar shows them. Types without one get a color that stays the same every time, rather than one that could change when Belie restarts.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained, and so is your team.

## [4.2.1] - 2026-11-27 - The team moves to the top bar

### Changed

- **The team lives on the top bar.** A new **Team** module shows your leader and its level; click it to open the team, with levels, badges, your streak, **Exp. Share** and **Walks the desktop**. Click a creature there to make it the leader. Add the module with **Add Team to the bar** on the **Team** page, or under **Top bar → Modules**, and move it like any other module.
- The **Team** page in Belie now holds the team's settings: the GitHub account it counts and the creature pack.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained, and so is your team. The Team module is not added to your bar on its own: choose **Add Team to the bar** on the **Team** page.

## [4.2.0] - 2026-11-27 - Subjects that stand out, and a team of critters

### Added

- **Automatic finds the subject in busy pictures too.** Under **Transitions → Style → Finding the subject**, choose **Download BiRefNet** to add a model that runs on this computer and picks out people, animals and things even when the background is not plain. It is a 224 MB download from rembg's releases on GitHub, checked before it is kept, and nothing is sent anywhere. Each wallpaper is cut out once, in the background, before it comes up; until then it gets the simple outline or colonies. **Remove the model** takes it away again.
- **A team of six critters.** The new **Team** page shows Mossbun, Cindrel, Driplet, Voltmite, Gloomoth and Pebblet, who level up with your GitHub contributions. A streak of days multiplies what they earn, badges fill as your total grows, and **Exp. Share** decides whether everyone shares or the leader takes it all. Click a creature to make it the leader.
- **The leader walks on your windows.** It strolls along the top of the window in front, hops onto a higher one, and walks on the taskbar when a window is maximized. Clicks go through it. Turn it off with **Walks the desktop**.
- **Count any GitHub account.** Leave **GitHub account** empty to count whoever is signed in to the GitHub CLI (`gh`), or type a name to count that account's public contributions, with or without the CLI. Changing the account starts the levels over.
- **Creature packs.** The critters are a small pack of sprites downloaded once with **Download creatures**, not part of the app. Paste another pack's address to use different creatures.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained. The model and the creatures are only downloaded when you ask for them.

## [4.1.0] - 2026-11-27 - A bar that gets out of the way

### Added

- **The top bar draws over windows and gets out of their way.** Windows now get the whole screen. The bar slides away while a window is under it and stays on an empty desktop. Rest the pointer at the top edge for a moment to bring it back; a quick click there, such as on a browser tab, still reaches the app. Turn off **Draw over windows and hide while one is under the bar** under **Top bar → Style** to give the bar its own strip again.
- **Apps remember their workspace.** Send a window to a workspace with **Alt + Shift + number** or the bar, and its app opens there from then on, taking you along. An app that hides in the tray, such as Spotify, also takes you back to its workspace when you open it again. See or change the list under **Workspaces → Apps and their workspaces**, or turn it off with **Remember which workspace each app opens on**.
- **Workspace previews.** Hover a workspace on the bar to see how it looked when you left it and which windows are on it.

### Changed

- Picture-in-picture videos, mini players and call windows stay visible when you switch workspaces. Turn this off with **Keep popout players and calls on every workspace** under **Workspaces**.

### Fixed

- Opening a workspace that has a profile no longer stops your schedules and triggers, also when its shortcut is a profile's shortcut too. Its wallpaper shows until the next schedule or trigger takes over, and your default profile stays the same.

### Removed

- **Automatic tiling.** Belie no longer arranges your windows, and the **Tiling** tab and its Ctrl + Alt shortcuts are gone. Windows stay where you put them. Workspaces, their shortcuts and their animations work as before.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained. Windows that were tiled stay where they are after the update.

## [4.0.6] - 2026-11-26 - Steadier update checks

### Fixed

- **Check for updates** no longer fails with “Couldn’t check for updates” when GitHub is limiting requests from your network. Belie now reads the newest release directly instead of going through GitHub’s request-limited service, and each check is a single small download.
- If you are more than one version behind, Belie downloads the complete update instead of a chain of small ones, which is also more reliable.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained.

## [4.0.5] - 2026-11-26 - Tighter local security

### Fixed

- Belie's background signals, such as switching the wallpaper, applying a profile or closing the app, now accept only your own Windows account. Before, other processes in the same sign-in could send them too.
- Another program can no longer stop Belie from saving by holding on to its save lock. Belie waits a moment, then saves anyway, and the file is still written safely in one step.
- Opening a Wallpaper Engine wallpaper passes its folder path safely, and a path with quotes or line breaks in it is refused instead of being sent on.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained.

## [4.0.4] - 2026-11-26 - Top bar stays put

### Fixed

- The top bar no longer disappears when Belie's window is closed to the tray, or whenever the desktop has focus. Windows reports the desktop as a full-screen app, and the bar used to hide for it. Now the bar only steps aside for an app that really covers its monitor, and comes back as soon as you switch away.
- The last letter of an italic song title or artist in the **Now playing** widget is no longer cut off at the edge.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained.

## [4.0.3] - 2026-11-26 - Safer shared looks

### Fixed

- A top bar look from someone else is checked more carefully before it can do anything. A look can no longer carry a hidden command that runs without being listed in the **commands in this look** review first, and choosing to use a look without its commands now clears all of them. Only Belie's own built-in actions, such as play, mute and switching the wallpaper, count as safe. Looks you make yourself are unaffected.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained.

## [4.0.2] - 2026-11-26 - Choose the bar, workspaces or neither

### Changed

- The top bar and workspaces are separate choices. Use both, either one or neither: **Top bar > Show the top bar** and **Workspaces > Use workspaces**.
- Workspaces run without the bar, opened with their shortcuts. Turning on the bar no longer turns on workspaces and tiling, and hiding the bar no longer stops them.
- What you were using stays on. If your bar was off, workspaces stay off too.
- **Show the top bar** is the first switch on the Top bar page.

### Fixed

- Opening Belie's window no longer changes which copy starts with Windows. A build or second copy could take over, and only an installed or complete portable copy can update itself. The installed copy takes its place back when it starts.
- A copy that cannot update itself now says so, and where it runs from, when Belie is installed on the PC.
- If an update check fails, as it can while Windows is still connecting, Belie tries again after five minutes instead of six hours.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained.

## [4.0.1] - 2026-11-26 - Steadier profile loading

### Fixed

- Opening a profile loads its wallpapers once. On a slower PC the list could fill, empty and fill again.
- Pressing Play in the transition preview while its pictures are loading now plays it once they are ready.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained.

## [4.0.0] - 2026-11-25 - A desktop of your own

Belie now has a top bar, workspaces with tiling, a wallpaper switcher and animated wallpaper transitions. The bar is off until you turn it on under **Top bar**; workspaces and tiling come with it and can each be turned off. Transitions start on, and can be turned off under **Transitions**.

### Top bar

- A bar along the top or bottom of every monitor, with 20 kinds of module: workspaces, window title, clock, date, media, visualizer, processor, memory, disk, network, volume, battery, uptime, weather, text, launchers, scripts, separators, the island and the wallpaper switcher.
- Eight looks to start from: Island, Notch, Mocha pills, Blocks, Glass, Terminal, Minimal and Neon. Your own can be saved, shared and opened as one file. Commands in a look from someone else are shown before you use it.
- The island shows the clock and the music, and grows for a new track, the volume or a workspace.
- Every module and part can be restyled on its own: colors, font, size, padding, border, rounding and shape. Colors can follow the wallpaper.
- A stylesheet in the part of CSS that Waybar users know. The bar follows as you type or save the file.
- Clicks, right clicks and scrolls on a module can run a command or one of Belie's actions.
- Volume, media controls, a player and a calendar open from the bar.

### Workspaces and tiling

- Up to nine workspaces on each monitor. Open one with Alt and a number, and add Shift to send the window there.
- Automatic tiling with gaps, animation and resizing that neighbors follow. Focus, swap, float and split tiles with Ctrl+Alt and the arrows, Ctrl+Alt+Shift and the arrows, Ctrl+Alt+F and Ctrl+Alt+J.
- A workspace can open a profile, and share its shortcut with one.
- Windows hidden on another workspace are brought back if Belie ends unexpectedly.

### Wallpaper switcher

- Ctrl+Alt+W shows the wallpapers of the profile you are on. Pick one and the slideshow carries on from there; the profile remembers it. Tab looks through another profile.
- Ctrl+Alt+PageDown and PageUp step through wallpapers.
- Slanted, carousel, filmstrip and grid layouts, with size, slant, spacing, outline, backdrop and keys to choose.

### Wallpaper transitions

- Ten ways for one wallpaper to give way to the next. Automatic finds a picture's subject, dims the old wallpaper, draws the subject's outline and spreads from it.
- Length, square size, direction, dimming and glow can be changed, with a preview.

### Widgets

- Nine music players, among them a turning record, a progress ring and a slim capsule.
- New widgets: system readings, weather, calendar, checklist and focus timer.

### Smoother and lighter

- Opening a workspace that has a profile no longer changes the wallpaper in the middle of the window animation; it waits until the windows are still.
- Window animations run ahead of the apps that are redrawing, and Windows no longer slows them down to save power.
- Neighboring tiles follow a dragged edge at your display's refresh rate.
- Visualizers share one listener, rest when hidden or silent, and stop behind full-screen apps.
- Reading the network and the volume no longer holds up the bar, and apps with changing titles cause far less work.
- Transitions are planned in the background, use fewer processor cores, and are skipped when windows cover the desktop.
- The bar and widgets share one process, and memory that was only needed for a moment is returned.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained. If a profile's shortcut is also a workspace's, such as Alt+1, both happen at once.

## [3.4.3] - 2026-11-22 - Widgets on every wallpaper

### Widgets

- One widget, every wallpaper: a widget now shows on every wallpaper in its profile and remembers its own spot on each wallpaper where you move it. Drag a widget on the desktop and that spot is kept for the wallpaper on screen; when the slideshow moves on, the widget moves to its spot for the next wallpaper.
- In the widget studio, **Arrange on** picks the profile's default spots or one wallpaper to arrange. The Layout tab shows whether a widget has its own spot there, and **Use default position** puts it back.
- Replaces per-wallpaper layouts (**Customize wallpaper** / **Use profile default**). Existing wallpaper layouts are converted automatically: each widget keeps the spot it had on that wallpaper and shows on the profile's other wallpapers again.
- Fixed a crash when pointing at the Layout information button in the widget studio.

### Discover

- New content rating filter: Safe only, Safe + sketchy, Sketchy only, NSFW only, Sketchy + NSFW, or Everything. Safe only remains the default.
- NSFW results use your own Wallhaven API key (**Wallhaven API key** button). Belie stores it encrypted for your Windows account and sends it only to wallhaven.cc. Downloaded sketchy or NSFW wallpapers are tagged in your library.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widgets, and shortcuts are retained.

## [3.4.2] - 2026-10-20 - A lighter Workspace

### Appearance and usability

- Larger wallpaper and desktop previews, compact profile/widget rows, and quieter panels with fewer borders and shadows.
- Secondary studio actions grouped in the More menu; widget visibility uses eye buttons, with existing controls and shortcuts retained.
- Responsive sidebar and stacked studio layout for narrow windows, visible keyboard focus, and reduced-motion support.
- Eight new themes: Obsidian, Nord, Dracula, Rose, Ocean, Mocha, Tokyo, and Sunset (13 themes total).
- Library tags now open from a compact Tags button instead of reducing the preview area.
- Tray menu follows the app's theme, font, hover colors, and accent checkmarks. Open Belie, profile switching, Pause automation, and Exit remain available.

### Rendering and reliability

- The main window uses WPF's hardware-capable rendering path; background widgets retain their existing rendering configuration.
- Widget editing reuses preview visuals instead of rebuilding each widget on every adjustment. Saved layouts change only through the existing save actions.
- Removed pane slide/fade and moving hover effects for steadier navigation.
- Retry brief Windows file-replacement contention without rewriting or discarding the previous saved data.
- Consolidated atomic JSON writes, preserved profiles after temporary read failures, and reduced repeated resolver work.
- Split large UI, model, and engine files into focused partials; added a codebase guide and nine stress scenarios.

### Updating

Read these notes offline at **Settings → App updates → What’s new**.

Open **Settings > App updates > Check for updates**, then choose **Update and restart**. Profiles, settings, schedules, widget layouts, and shortcuts are retained. Alternatively, install **Belie-win-Setup.exe** or extract the entire **Belie-win-Portable.zip**. Exit an older running instance before launching a portable build.

### Validation

Release compilation and the UI integration flow pass, including tray palette/target checks across all 13 themes. Regression and stress coverage includes persistence, profile selection, widget editing, layouts, and update controls. This restricted host cannot read the Windows desktop media session; that existing integration check still requires an interactive Windows session.

## [3.4.1] - Patch notes inside Belie

### What changed

- Added an in-app **What’s new** window with release notes and instructions for using Wallpaper Studio.
- Bundled the notes with the app so they remain readable offline.
- Added **Release notes** beside an available update, so future updates can explain their changes before installation.
- Release packages now include the same versioned patch notes used on GitHub.

### Where to find it

Update to 3.4.1, then open **Settings → App updates → What’s new**. The window also includes the full Wallpaper Studio guide from 3.4.0 below.

When another update is available, choose **Release notes** in the update notice or Settings to read the notes supplied with that update. **What’s new** continues to show the notes bundled with your installed version.

### Getting started with Wallpaper Studio

1. Open a profile, preview a wallpaper, and choose **Compose widgets**. You can also open **Widgets** from the sidebar and select a profile.
2. Select a wallpaper and choose **Customize wallpaper** to give it an independent widget layout.
3. Open **Styles catalogue**, choose a clock or visualizer, customize it, and press **Create**. For an existing widget, press **Save** after changing it.
4. Drag unlocked widgets directly on the canvas. Save each edited widget to keep its new position.
5. Turn on the profile’s slideshow and shuffle as usual. Belie automatically restores each wallpaper’s matching layout when it becomes active.

### Updating

Open **Settings → App updates → Check for updates**, then choose **Update and restart**. Existing profiles and settings are retained. For a new installation, use **Belie-win-Setup.exe**, or extract the complete **Belie-win-Portable.zip** for a portable installation.

## [3.4.0] - Wallpaper Studio and styles catalogue

### What changed

- A wallpaper canvas for composing a complete desktop look with clocks, visualizers, and other widgets.
- Independent widget layouts for individual wallpapers, with automatic switching during slideshows and shuffle.
- A visual catalogue with **10 clock designs** and **8 visualizer styles**, plus a standalone audio visualizer widget.
- Customizable fonts, colors, opacity, widget sizes, visualizer density, line thickness, audio sensitivity, and motion smoothing.
- Optional wallpaper color matching, saved layout presets, personal skins, and skin import/export.
- Background loading for wallpaper previews and a more compact widget editor.

### Open the studio

From **Profiles**, select a profile and preview the wallpaper you want to work with, then choose **Compose widgets**. Alternatively, open **Widgets** from the sidebar and choose a profile in the top selector.

### Profile defaults and wallpaper-specific layouts

1. Choose **Profile default** beside **Editing:** to edit the profile’s shared layout. Wallpapers with their own layouts are unaffected.
2. To make a particular wallpaper look different, select it and choose **Customize wallpaper**. Belie starts with an independent copy of the profile’s default widgets.
3. Add widgets, change their styles, or move unlocked widgets on the wallpaper canvas. Press **Create** for a new widget or **Save** for each edited widget.
4. Repeat for other wallpapers in the profile. Choose **Use profile default** to remove a wallpaper’s custom composition and return to the shared default.

Wallpapers without a custom layout use the profile default. Widgets assigned to **General · all profiles** remain visible across changes. Custom layouts belong to their profile, so the same image can have a different look in another profile.

### How slideshow and shuffle work

Keep your usual slideshow interval and **Shuffle the collection** setting under the profile’s **Playback** tab. Each time a wallpaper is applied successfully, Belie switches to that wallpaper’s saved composition. There is no need to reassign widgets after each shuffle.

Enable **Follow active wallpaper** in the studio to keep the preview on your desktop’s current wallpaper while no widget is being edited. This only controls the studio preview; it does not change your slideshow settings. While a widget is open in the editor, the canvas stays on that composition so a slideshow change does not interrupt your work.

### Clock and visualizer skins

Open **Styles catalogue** and choose **Clocks** or **Visualizers** to browse previews against your wallpaper. Selecting a skin from the studio creates a widget draft; press **Create** to keep it.

To restyle an existing clock, visualizer, or compatible music widget, select it and open **Style → Browse skins**. You can pair a clock with a visualizer or use them as separate widgets. Visualizers react to desktop audio and settle when playback is silent; catalogue previews demonstrate their motion without capturing audio.

Use the Style controls to adjust the design, shape, fonts, colors, and motion. **Use wallpaper colors** samples the selected wallpaper for a coordinated palette. Press **Save** to apply your widget edits.

### Reuse a look

- **Save as preset** stores the selected canvas’s saved arrangement as a named preset. Save each widget’s edits first. Find presets under **Layout presets** or the catalogue’s **Saved layouts** tab. Applying one replaces that canvas’s local widgets with an independent copy.
- **Style → Save skin** stores a customized appearance under **Styles catalogue → My styles**. Saving a skin does not apply an unsaved widget draft; save the widget separately.
- **Export skin** writes a skin file you can share. **Import skin…** in the catalogue adds a skin file to **My styles**.

Changes to a copied layout do not automatically change other wallpapers or the saved preset.
