# Custom YouTube Downloader

A desktop app for Windows, Linux and macOS for finding movies and series, saving YouTube videos you have permission to download, and searching your offline library. All three editions share the download, playlist, subtitle, speech-timing and library code.

## Choose a download

| Computer | Release file | How to open it |
| --- | --- | --- |
| Windows | `Windows.zip` | Extract it and run **Custom YouTube Downloader.exe**. |
| Linux desktop (Intel/AMD or ARM64) | `linux-x64.tar.gz` or `linux-arm64.tar.gz` | Extract into a permanent folder and run `./CustomYouTubeDownloader` there. Use `./install-menu.sh` to add the app to your applications menu. |
| Mac with Apple silicon | `osx-arm64.zip` | Unzip, drag **Custom YouTube Downloader.app** to Applications, and open it. |
| Intel Mac | `osx-x64.zip` | Use the Intel archive, then open the app from Applications. |

These are filename endings. The Linux and macOS packages include their .NET runtime. To download videos, install yt-dlp, FFmpeg (with FFprobe), and Node.js 22 or newer. Linux narration uses eSpeak NG and macOS uses its built-in English voice. The guide includes setup commands, the optional Whisper model, and instructions for macOS's per-app approval prompt. [Latest release](https://github.com/William-osei/custom-youtube-downloader/releases/latest) · [Linux and macOS setup](packaging/GETTING-STARTED.md)

## Install or update on Windows

Download the Windows ZIP from [GitHub Releases](https://github.com/William-osei/custom-youtube-downloader/releases/latest) and extract it to a permanent folder. On a first install, use 64-bit Windows with .NET Framework 4.8 and Node.js 22 or later. Run `.\setup-engines.ps1` from PowerShell in the extracted folder. For offline speech translation, also run `.\setup-translation.ps1`.

To update an existing copy, close the app and extract the new ZIP into the same folder, replacing the matching files. Keep the executable, its `.exe.config` file, and the `tools` folder together. The title bar shows the installed version. Choose **Releases** in the app to find updates.

## Use the app

1. Open **Custom YouTube Downloader** from your desktop shortcut or run the executable in this project folder.
2. In **Download**, paste a YouTube video, Shorts, or playlist link, or choose **Paste links** to append links from the clipboard. For a batch, use one link per line. Choose a download folder or use **Downloads\Offline Videos**.
3. Choose the video quality and file format. In **Audio & subtitles**, select **Use English tracks** for YouTube English audio and English subtitles, or **Use character voices** to generate an English dub. Choose **Chinese only** under **Source audio** to request a YouTube Chinese track with English subtitles. These source-only choices require the upload to offer the requested language. Enter a category and series to group the videos, or leave them blank for automatic folders.
4. Click **Start downloads**. Open **Library** to search, play a saved video, or find its files. **Details** shows the result of each job.

Use the sidebar or **Ctrl+1** through **Ctrl+5** to switch between Download, Library, Discover, Watchlist, and History. **Ctrl+Tab** moves to the next workspace and **Ctrl+Shift+Tab** moves back. The sidebar switches to icons in narrow windows, and the settings stack vertically.

Maximize the window to use the desktop work area, or press **F11** for full screen. Press **Esc** or **F11** to return to your previous window size. On short displays, scroll inside the workspace to reach the remaining controls.

## Simultaneous downloads and playlists

**Simultaneous downloads** accepts 1 through 20, with 3 selected by default. Paste multiple links or a playlist, then select **Start downloads** once. The app fills available download slots as videos finish. The status area shows how many items have finished and which are downloading or processing. Subtitle and voice processing run one video at a time alongside the transfers. **Cancel** stops the batch and leaves finished files in the library.

To download a full playlist, copy the link from the playlist page or its **Share** button. A link to a video inside a playlist still downloads the selected video. You can mix playlists and individual videos in the same batch. The app saves available playlist entries in a folder named after the playlist and numbers their files in playlist order. A custom series name replaces the playlist title. Unavailable entries are counted in **Details**.

## Download history and retries

**History** tracks recent videos that started downloading. Filter to **Saved videos** or **Needs retry**, then select a row to play the file, open its folder, or copy its YouTube link. **Retry video** tries one failed, cancelled, or interrupted video using its original quality, format, subtitle choice, folder, and playlist number. If the downloader still has the matching partial file, it can resume from that file.

History stays on this computer and keeps the most recent 200 finished entries. Videos saved before this feature still appear in **Library**. A saved video stays available even if its subtitle job is interrupted.

If English audio is interrupted, open **History → Needs retry**. Choose **Play original** to watch the saved video or **Retry English audio** to finish the dub. The app can reuse the original from its download folder.

## English audio

**English + original** includes a published English track and keeps the original language when YouTube identifies and serves both. Open the player's **Audio** menu to switch tracks. **English only** and **Chinese only** save a single source audio track. Check **History** for the audio verified in your download.

For a separate locally narrated copy, enable **Generate synthetic English narration** in Download, or select an original MP4 or MKV in **Library**. Choose an **Audio style** before starting the download or selecting **Create English audio**.

| Audio style | What you hear |
| --- | --- |
| Faithful translation | An English voice reads the timed translation, including names and numbers as written. This is the default. |
| Serious storyteller | The same translated dialogue in a lower, more measured voice. |
| Sarcastic storyteller | The dialogue plus an occasional spoken “Narrator’s aside.” The app recognizes particular story situations and adds a remark only when there is room before the next line. |
| Character voices (English only) | The app uses higher and lower voices based on the audible timing and pitch of the original dialogue. Uncertain cues use the narrator voice. The new video contains English narration and English subtitles. |

Each style creates a separate video. **Faithful**, **Serious**, and **Sarcastic** include the original soundtrack as a selectable track. Character voices are estimated from the audio and may need correction when voices overlap or an upload uses a single narrator. In **Library → Edit English text**, use the **Character voice** setting on a line to choose **Lower**, **Higher**, or **Narrator**, then save and create the dub again.

For more natural offline character voices, install Python 3.12 and run `python setup-voices.py` from the extracted release folder. From a source checkout run `python packaging/setup-voices.py`. The optional setup installs a 99 MiB Kokoro model with separate lower, higher, and narrator voices. Audio and subtitles are processed on your device. Character dubbing can also use the system voices.

### Review a translation

In **Library**, select the original video and choose **Edit English text**. If it has no English transcript yet, choose **Generate English subtitles** first. Select a line, click **Listen to original** to hear that part of the source, and correct the wording. **Save corrections** (Ctrl+S) preserves the cue times and backs up the previous SRT. Choose **Create English audio** to hear the revised words.

To revisit an older automatic translation, use **Retranslate from audio** in the editor. Leave the source language on **Automatic**, or choose the language being spoken if detection got it wrong. The app runs the installed model on the original dialogue and keeps the previous SRT beside the video. A normal download reuses an existing English SRT, including your edits.

## Find movies and series

Open **Discover**, type a title, pick **Movies**, **TV series**, or both, and select a country. In-app results come from [Wikidata](https://www.wikidata.org/), [TVmaze](https://www.tvmaze.com/api), [the Apple storefront](https://developer.apple.com/library/archive/documentation/AudioVideo/Conceptual/iTuneSearchAPI/), [Internet Archive](https://archive.org/), and YouTube where relevant. Internet Archive and YouTube listings can be clips, trailers, or other related material. A catalog result identifies a title and does not establish streaming availability.

Select a result to open its source or official site. The **Open search** button checks sites such as JustWatch, Netflix, Prime Video, Apple TV, and Plex in your browser, even if the catalogs return nothing. **Web · where to watch** searches the wider web using your country. Some streaming services require you to sign in to see their results.

For a YouTube result, **Add YouTube link** puts that upload in the Download tab so you can check your settings before starting.

## Watchlist and preferences

Select a finder result and click **Save to watchlist**. In **Watchlist**, use **Find this title** to refresh its results or **Open saved link** to revisit the original source. Saved titles, your download folder, quality, format, subtitle choice, and search country are kept locally in your Windows app data and survive closing the app.

## Subtitles

The Download screen can save original captions, English subtitles, or both. It checks the available YouTube tracks, including creator captions and automatic English tracks. If YouTube cannot deliver the requested captions, the app can use an embedded subtitle or the installed offline Whisper translator. Local speech translation can take time on a long video.

Open your player's **Subtitles** menu to select the saved track in the MP4 or MKV. Matching `.srt` files are also saved beside the video and can be opened manually. For an earlier download, use **Library → Generate English subtitles**. The app can use the YouTube link recorded in History to retrieve missing captions. If embedding fails, the download details identify the usable external SRT.

## Library folders

New videos go under **download folder → category → series**. Automatic grouping looks at YouTube's category and can use an identified series, a playlist name from a video link, or an episode title. It uses the channel when a series can't be identified. Other videos already in the chosen folder still appear in Library.

**MKV** keeps the best available video and audio streams without re-encoding. **MP4** selects H.264 video and AAC audio for wider compatibility. The actual resolution depends on the source and the selected format. VLC can play MKV files.

## Build from a clone

For the Linux and macOS desktop, use the .NET 10 SDK and run `dotnet run --project Portable/Downloader.csproj`. Build a self-contained release for a specific processor with `dotnet publish Portable/Downloader.csproj -c Release -r linux-x64 --self-contained true -o output`. The other supported targets are `linux-arm64`, `osx-arm64`, and `osx-x64`. The package builder accepts that folder through `python packaging/package.py --rid linux-x64 --publish output --version 1.5.0 --output bin` and requires Pillow. Building a Mac package on macOS also requires the system codesign tool.

Use 64-bit Windows with .NET Framework 4.8 and Node.js 22 or later. From PowerShell in the clone, run:

```powershell
.\setup-engines.ps1
.\setup-translation.ps1
.\build.ps1
```

The first script installs the local yt-dlp, FFmpeg, and FFprobe tools. The second downloads the multilingual Whisper medium Q5 model (539 MB) for local speech translation. Run the translation setup again when upgrading from a base-model installation to enable medium. Older installs with only the base model still work. Medium uses more CPU time and can run considerably slower than playback on a laptop. Check uncertain words, especially proper names, against the original audio.

Run **Custom YouTube Downloader.exe** after building and keep `tools` beside it. The repository excludes binaries, downloaded media, and local app settings, including history and watchlist files.

Run `.\test.ps1` to check caption selection, transcript editing, keyboard navigation, layouts, overlapping downloads, cancellation and retries. With the media engines and an English voice installed, `.\test.ps1 -Media` also checks real narration, subtitle timing, audio previews and preservation of the original streams. For a new version, update both `AppIdentity.Version` and `Version` in `Portable/Downloader.csproj`. Tag the release commit and build all five packages from that tag. Use `.\package.ps1` for the Windows ZIP.

To check the published Linux and macOS downloads, open **Actions → Linux and macOS desktop → Run workflow**, choose `main`, and enter the release tag. Each native runner verifies its archive against GitHub's SHA-256 digest, opens all five workspaces and generates a dubbed test video. The Mac runners also open the app through Finder's launch service. Leave the tag empty to build and test the selected branch.

Private playlists, rentals, and other restricted or unavailable videos may not download. [YouTube terms](https://www.youtube.com/t/terms)

## App artwork

The Download studio header uses [film-reel.jpg](assets/film-reel.jpg), generated with the built-in ImageGen tool.

<details>
<summary>Film-reel artwork prompt</summary>

Use case: photorealistic editorial still life. Asset: widescreen photographic print for the masthead of an elegant film library desktop application. Panoramic 3:1 horizontal image, approximately 1536x512. On a deep petroleum-green matte studio tabletop sits a dramatic large vintage brushed-silver 35mm cinema film reel with broad circular cutouts, wound dark amber translucent acetate film unspooling and curling to the right into a single graceful loop. Top down three-quarter close-up with sharp tactile grain and warm illuminated edges, analog cinema journal art direction. Put ALL of the reel on the far right half of the image, artistically cropped at the high right corner, with film in the middle right. Left 55% of the image is dark deep evergreen empty subtle gradient / tabletop, calm room for overlay text. Rich black-green and warm copper, high contrast, sophisticated. No text, letters, logos, graphic frames, badges, people or watermarks.

</details>

The built-in image generator created `assets/app-icon.png`. The Windows icon in `assets/app-icon.ico` includes twelve sizes from 16 to 256 pixels, including 20, 28, 40 and 56 pixels for fractional display scales.

> Use case: logo-brand. Create a distinctive Windows desktop app icon for Custom YouTube Downloader. A compact rounded midnight-navy tile holds one bold mint-green downward arrow that ends in a coral-orange film tray. The tray has two simple negative-space perforations to suggest film. Centered symmetrical silhouette, flat vector-like edges with subtle depth, high contrast, fills most of square with a transparent margin. Readable at 16 pixels. No text, no letters, no branding, no YouTube logo, no extra ornaments.
