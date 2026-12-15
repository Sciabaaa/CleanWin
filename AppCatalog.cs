using System;
using System.Collections.Generic;

namespace CleanUninstaller;

// What is shown about an app. Site is its official page, Host where winget downloads it from.
internal sealed record CatalogApp(string Category, string Name, string Id, string Description,
    string Site, string Host, string Publisher);

// The apps offered in Get Apps: "name|winget id|description|site|download host|publisher",
// grouped under "#category". Taken from microsoft/winget-pkgs on 2026-12-13.
internal static class AppCatalog
{
    private const string Text = """
        #Browsers
        Google Chrome|Google.Chrome|Google's fast web browser, with sync across your devices.|https://www.google.com/chrome/|dl.google.com|Google LLC
        Mozilla Firefox|Mozilla.Firefox|Free, open source web browser with strong privacy tools.|https://www.mozilla.org/firefox/|download-installer.cdn.mozilla.net|Mozilla
        Brave|Brave.Brave|Secure, Fast & Private Web Browser with Adblocker.|https://brave.com/download|github.com|Brave Software Inc
        Microsoft Edge|Microsoft.Edge|Microsoft's web browser, built on Chromium.|https://www.microsoft.com/en-us/edge|download.microsoft.com|Microsoft Corporation
        Opera|Opera.Opera|Web browser with a built-in VPN, ad blocker and sidebar apps.|https://www.opera.com/browsers/opera|get.geo.opera.com|Opera Software
        Opera GX|Opera.OperaGX|The Opera browser for gamers, with limits for CPU, memory and network.|https://www.opera.com/gx|get.geo.opera.com|Opera Software
        Vivaldi|Vivaldi.Vivaldi|Powerful, Personal and Private web browser.|https://vivaldi.com/desktop/|downloads.vivaldi.com|Vivaldi Technologies AS.
        Tor Browser|TorProject.TorBrowser|Protect yourself against tracking, surveillance, and censorship.|https://www.torproject.org/|archive.torproject.org|Tor Project
        LibreWolf|LibreWolf.LibreWolf|A custom version of Firefox, focused on privacy, security and freedom.|https://librewolf.net/|dl.librewolf.net|LibreWolf
        Waterfox|Waterfox.Waterfox|Fast and Private Web Browser.|https://www.waterfox.net/|cdn.waterfox.com|BrowserWorks
        Zen Browser|Zen-Team.Zen-Browser|Zen is the best way to browse the web.|https://zen-browser.app/|github.com|Zen OSS Team
        Floorp|Ablaze.Floorp|Floorp is built on Firefox and was built in Japan and is a new browser with excellent privacy & flexibility.|https://floorp.app/en|github.com|Ablaze
        Chromium|Hibbiki.Chromium|Stable Chromium build for Windows 64-bit, nothing fancy.|https://github.com/Hibbiki/chromium-win64|github.com|The Chromium Authors
        ungoogled-chromium|eloston.ungoogled-chromium|Google Chromium without dependency on Google web services.|https://github.com/ungoogled-software/ungoogled-chromium-windows/releases|github.com|ungoogled-chromium Authors
        Pale Moon|MoonchildProductions.PaleMoon|The best browser with fast site rendering, advanced privacy, a sleek design and innovative features.|https://www.palemoon.org/download.shtml|rm-eu.palemoon.org|Moonchild Productions
        Mullvad Browser|MullvadVPN.MullvadBrowser|Mullvad Browser is a privacy-focused web browser developed in collaboration between Mullvad VPN and the Tor Project.|https://mullvad.net/browser|github.com|Mullvad VPN
        Thorium|Alex313031.Thorium|A fast build of Chromium, tuned for performance.|https://thorium.rocks/|github.com|The Thorium Authors
        Arc|TheBrowserCompany.Arc|A browser organized in Spaces, with split view and themes.|https://arc.net/|releases.arc.net|The Browser Company of New York
        Firefox ESR|Mozilla.Firefox.ESR|Get the Firefox Extended Support Release or Rapid Release browser for comprehensive data security and data protection.|https://www.mozilla.org/firefox/enterprise/|download-installer.cdn.mozilla.net|Mozilla
        Firefox Developer Edition|Mozilla.Firefox.DeveloperEdition|Firefox Browser Developer Edition|https://www.mozilla.org/firefox/developer/|download-installer.cdn.mozilla.net|Mozilla
        Google Chrome Beta|Google.Chrome.Beta|Try new features with Chrome Beta|https://www.google.com/chrome/beta/|dl.google.com|Google LLC
        Microsoft Edge Beta|Microsoft.Edge.Beta|Microsoft Edge is a cross-platform web browser built for modern life.|https://www.microsoft.com/en-us/edge|download.microsoft.com|Microsoft Corporation
        Brave Beta|Brave.Brave.Beta|Brave Beta is an early preview for new versions of Brave that showcases the newest advances that we're bringing to your browser.|https://brave.com/download-beta|github.com|Brave Software Inc
        Min|MinBrowser.Min|A fast, minimal browser that protects your privacy.|https://minbrowser.org/|github.com|PalmerAL
        Basilisk|Basilisk.Basilisk|A XUL-based web-browser built on top of the Unified XUL Platform (UXP).|https://www.basilisk-browser.org/download.html|dl.basilisk-browser.org|Basilisk Development Team
        Maxthon|Maxthon.Maxthon|Browse with wings.|https://www.maxthon.com/download/|github.com|The Maxthon Authors
        qutebrowser|qutebrowser.qutebrowser|A keyboard-focused browser with a minimal GUI.|https://www.qutebrowser.org/|github.com|qutebrowser.org
        DuckDuckGo|DuckDuckGo.DesktopBrowser|An everyday web browser that truly protects your privacy.|https://duckduckgo.com/windows|windows-cdn.duck.com|DuckDuckGo
        #Communication
        Discord|Discord.Discord|Voice, video and text chat for communities and friends.|https://discord.com/download|stable.dl2.discordapp.net|Discord Inc.
        Telegram|Telegram.TelegramDesktop|A cloud-based mobile and desktop messaging app with a focus on security and speed.|https://desktop.telegram.org/|td.telegram.org|Telegram FZ-LLC
        Signal|OpenWhisperSystems.Signal|Signal is an encrypted communications application.|https://www.signal.org/|updates.signal.org|Signal Messenger, LLC
        Zoom|Zoom.Zoom|Video meetings, team chat and phone calls.|https://zoom.us/|zoom.us|Zoom
        Microsoft Teams|Microsoft.Teams|Meetings, chat and shared work for teams.|https://www.microsoft.com/microsoft-teams/group-chat-software|teamsinstaller.public.onecdn.static.microsoft|Microsoft Corporation
        Slack|SlackTechnologies.Slack|Slack brings the team together, wherever you are.|https://slack.com/|downloads.slack-edge.com|Slack Technologies Inc.
        Viber|Rakuten.Viber|Free and secure calls and messages to anyone, anywhere.|https://www.viber.com/|download.cdn.viber.com|Rakuten
        Element|Element.Element|Secure collaboration and messaging.|https://element.io/download|packages.element.io|Element
        Thunderbird|Mozilla.Thunderbird|Free and open source email client, with calendar and contacts.|https://www.thunderbird.net/|download-installer.cdn.mozilla.net|Mozilla
        Webex|Cisco.Webex|With industry leading video conferencing, calling, and contact center solutions, Webex fuels hybrid work for businesses of all…|https://www.webex.com/|binaries.webex.com|Cisco Systems, Inc
        Mattermost|Mattermost.MattermostDesktop|Access your Mattermost instance with your credentials using the desktop app.|https://mattermost.com/apps/|github.com|Mattermost, Inc.
        Rocket.Chat|RocketChat.RocketChat|Rocket.Chat is the leading open source team chat software solution.|https://rocket.chat/|github.com|Rocket.Chat Support
        TeamSpeak|TeamSpeakSystems.TeamSpeakClient|Use crystal clear sound to communicate with your team mates cross-platform with military-grade security, lag-free performance…|https://www.teamspeak.com/en/|files.teamspeak-services.com|TeamSpeak Systems GmbH
        Mumble|Mumble.Mumble.Client|Low-latency and high quality voice chat primarily intended for use while gaming.|https://www.mumble.info/|github.com|Mumble VoIP
        Vesktop|Vencord.Vesktop|A cross platform electron-based desktop app aiming to give you a snappier Discord experience with Vencord pre-installed.|https://github.com/Vencord/Vesktop|github.com|Vencord
        Proton Mail|Proton.ProtonMail|Keep your conversations private with Proton Mail, an encrypted email service based in Switzerland.|https://proton.me/mail|proton.me|Proton
        Mailspring|Foundry376.Mailspring|Boost your productivity and send better email with Mailspring, the best mail client for Mac, Linux, and Windows.|https://www.getmailspring.com/|github.com|Foundry 376, LLC
        eM Client|eMClient.eMClient|Fast email client with full Gmail, Hotmail and other services synchronization.|https://www.emclient.com/|cdn-dist.emclient.com|eM Client s.r.o.
        Session|Session.Session|Onion routing based messenger.|https://getsession.org/|github.com|Oxen Labs
        WeChat|Tencent.WeChat|Connecting a billion people with calls, chats and more|https://windows.weixin.qq.com/?lang=en_US|dldir1v6.qq.com|Tencent
        KakaoTalk|Kakao.KakaoTalk|Leading messenger service in South Korea. Chat and call anytime, anywhere, in real-time for free using KakaoTalk.|https://www.kakaocorp.com/|app-pc.kakaocdn.net|Kakao Corp.
        Wire|wire.wire|The most secure collaboration platform.|https://github.com/wireapp/wire-desktop|wire-app.wire.com|Wire
        Threema|Threema.Threema|Communicate with friends and family in complete confidentiality – no data snooping, no metadata collection, no compromises.|https://threema.com/en/products/private|releases.threema.ch|Threema GmbH
        Beeper|Beeper.Beeper|All your chats in one app. Yes, really.|https://www.beeper.com/download|beeper-desktop.download.beeper.com|Beeper Inc.
        Ferdium|Ferdium.Ferdium|Messaging app for WhatsApp, Slack, Telegram, HipChat, Hangouts and many many more.|https://github.com/ferdium/ferdium-app|github.com|Ferdium Contributors
        Guilded|Guilded.Guilded|Guilded upgrades your group chat and equips your server with integrated event calendars, forums, and more – 100% free.|https://www.guilded.gg|www.guilded.gg|Guilded, Inc.
        Jitsi Meet|Jitsi.Meet|Jitsi Meet is an open-source (Apache) WebRTC JavaScript application that uses Jitsi Videobridge to provide high quality, secure and…|https://jitsi.org/|github.com|Jitsi Team
        Betterbird|Betterbird.Betterbird|Betterbird is a fork of Mozilla Thunderbird with additional features and bugfixes.|https://www.betterbird.eu/downloads/|www.betterbird.eu|Betterbird Project
        Spark|Readdle.Spark|Smart. Focused. Email.|https://sparkmailapp.com/|downloads.sparkmailapp.com|Spark Mail Limited
        Delta Chat|DeltaChat.DeltaChat|A decentralized and secure messenger app|https://delta.chat/en/download|download.delta.chat|DeltaChat Developers
        Legcord|smartfrigde.Legcord|Legcord is a custom client designed to enhance your Discord experience while keeping everything lightweight.|https://legcord.app/|github.com|smartfrigde
        Zulip|Zulip.Zulip|Desktop client for Zulip, an open source team chat application.|https://zulip.com/apps/|github.com|Kandra Labs, Inc.
        HexChat|HexChat.HexChat|An IRC client based on XChat.|https://hexchat.github.io/|github.com|HexChat
        Kotatogram|Kotatogram.Kotatogram|Kotatogram Desktop, being based on Telegram Desktop, has all its features, but it also has some more useful and cosmetic features.|https://kotatogram.github.io/|github.com|Kotatogram
        Proton Mail Bridge|Proton.ProtonMailBridge|Use Proton Mail with your desktop email client|https://proton.me/mail/bridge|github.com|Proton AG
        Lark (Feishu)|ByteDance.Feishu|A new way to collaborate|https://www.feishu.cn/en/|sf3-cn.feishucdn.com|Beijing Feishu Technology Co., Ltd.
        #Games
        Steam|Valve.Steam|Steam is the ultimate destination for playing, discussing, and creating games.|https://store.steampowered.com/about/|cdn.akamai.steamstatic.com|Valve Corporation
        Epic Games Launcher|EpicGames.EpicGamesLauncher|The Epic Games Store and Unreal Engine launcher.|https://epicgames.com/download|epicgames-download1.akamaized.net|Epic Games, Inc.
        EA app|ElectronicArts.EADesktop|Play great PC games and connect with your friends, all in one place.|https://www.ea.com/ea-app|origin-a.akamaihd.net|Electronic Arts
        Ubisoft Connect|Ubisoft.Connect|Launcher and friends service for Ubisoft games.|https://ubisoftconnect.com/|static3.cdn.ubi.com|Ubisoft
        GOG Galaxy|GOG.Galaxy|All your games and friends in one place.|https://www.gog.com/galaxy|content-system.gog.com|GOG.com
        Battle.net|Blizzard.BattleNet|Launcher client for Blizzard games.|https://download.battle.net/en-us/desktop|downloader.battle.net|Blizzard Entertainment
        Playnite|Playnite.Playnite|Playnite is an open source video game library manager with one simple goal: To provide a unified interface for all of your games.|https://playnite.link/|github.com|Josef Nemec
        Heroic Games Launcher|HeroicGamesLauncher.HeroicGamesLauncher|Heroic is an Open Source Game Launcher for Linux, Windows and MacOS.|https://github.com/Heroic-Games-Launcher/HeroicGamesLauncher|github.com|Heroic Games Launcher
        Prism Launcher|PrismLauncher.PrismLauncher|A custom launcher for Minecraft that allows you to easily manage multiple installations of Minecraft at once.|https://github.com/PrismLauncher/PrismLauncher|github.com|Prism Launcher Contributors
        Minecraft Launcher|Mojang.MinecraftLauncher|Official launcher for Minecraft, a sandbox voxel game.|https://www.minecraft.net/|launcher.mojang.com|Mojang
        Modrinth App|Modrinth.ModrinthApp|The Modrinth App is a unique, open source Minecraft launcher that allows you to play your favorite mods, and keep them up to…|https://modrinth.com/app|launcher-files.modrinth.com|Modrinth
        CurseForge|Overwolf.CurseForge|Download and manage your addons and mods with the CurseForge app!|https://curseforge.overwolf.com/|curseforge.overwolf.com|Overwolf
        Amazon Games|Amazon.Games|Amazon Games app is a Windows PC game launcher that allows you to claim, download, and play new and classic Windows PC games…|https://gaming.amazon.com/home|download.amazongames.com|Amazon.com Services, Inc.
        itch|ItchIo.Itch|Install, update and play indie games.|https://itch.io/app|broth.itch.zone|itch corp.
        Parsec|Parsec.Parsec|Remote desktop you’ll actually love, in crystal clear, interactive HD.|https://parsec.app/|builds.parsec.app|Parsec Cloud Inc.
        Moonlight|MoonlightGameStreamingProject.Moonlight|Play games remotely from your NVIDIA GameStream-enabled PC.|https://moonlight-stream.org/|github.com|Moonlight Game Streaming Project
        Sunshine|LizardByte.Sunshine|Sunshine is a Gamestream host for Moonlight.|https://github.com/LizardByte/Sunshine|github.com|LizardByte
        RetroArch|Libretro.RetroArch|RetroArch is a frontend for emulators, game engines and media players.|https://www.retroarch.com/|buildbot.libretro.com|Libretro
        Dolphin Emulator|DolphinEmulator.Dolphin|Dolphin emulates the Nintendo GameCube and Nintendo Wii on your PC.|https://dolphin-emu.org|dl-mirror.dolphin-emu.org|Dolphin Team
        PPSSPP|PPSSPPTeam.PPSSPP|PPSSPP can run your PSP games on your PC in full HD resolution; it can even upscale textures that would otherwise be too…|https://www.ppsspp.org/|www.ppsspp.org|PPSSPP Project
        PCSX2|PCSX2Team.PCSX2|A free and open-source PlayStation 2 (PS2) emulator.|https://github.com/PCSX2/pcsx2|github.com|PCSX2 Team
        NVIDIA GeForce NOW|Nvidia.GeForceNow|GeForce NOW connects to digital PC game stores so you can stream the library of games you already own.|https://www.nvidia.com/en-us/geforce-now|ota-downloads.nvidia.com|NVIDIA Corporation
        Roblox|Roblox.Roblox|One platform. Millions of ways to engage.|https://www.roblox.com/download|setup.rbxcdn.com|Roblox Corporation
        Nexus Mods Vortex|NexusMods.Vortex|Vortex is the new, modern mod manager from Nexus Mods.|https://github.com/Nexus-Mods/Vortex|github.com|Black Tree Gaming Ltd.
        Cemu|Cemu.Cemu|Nintendo Wii U Emulator|https://github.com/cemu-project/Cemu|github.com|Cemu
        mGBA|JeffreyPfau.mGBA|An open-source Game Boy Advance emulator.|https://mgba.io|github.com|Jeffrey Pfau
        xemu|xemu-project.xemu|Original Xbox Emulator|https://github.com/xemu-project/xemu|github.com|xemu Project
        MAME|MAMEdev.MAME|A multi-purpose emulation framework. Its purpose is to preserve decades of software history.|https://www.mamedev.org/index.php|github.com|MAMEdev
        ScummVM|ScummVM.ScummVM|ScummVM is a program which allows you to run certain classic graphical adventure and role-playing games, provided you already have their…|https://www.scummvm.org/|downloads.scummvm.org|The ScummVM Team
        DOSBox-X|joncampbell123.DOSBox-X|DOSBox-X is an open-source DOS emulator for running DOS games and applications.|https://github.com/joncampbell123/dosbox-x|github.com|joncampbell123 [DOSBox-X Team]
        Project64|Project64.Project64|Nintendo 64 Emulator|https://github.com/project64/project64|www.pj64-emu.com|Project64 Development Team
        Vita3K|Vita3K.Vita3K|Experimental PlayStation Vita emulator.|https://github.com/Vita3K/Vita3K|github.com|Vita3K
        ES-DE|ES-DE.EmulationStation-DE|EmulationStation Desktop Edition is a frontend for browsing and launching games from your multi-platform game collection.|https://www.es-de.org/|gitlab.com|Leon Styhre
        XIVLauncher|goatcorp.XIVLauncher|XIVLauncher (abbreviated as XL) is a faster launcher for Final Fantasy XIV, with various available addons and enhancements to the game!|https://github.com/goatcorp/FFXIVQuickLauncher|github.com|goaaats
        osu!|ppy.osu|rhythm is just a *click* away!|https://osu.ppy.sh/|github.com|ppy Pty Ltd
        VALORANT (Europe)|RiotGames.Valorant.EU|A 5v5 character-based tactical shooter|https://playvalorant.com/|valorant.secure.dyn.riotcdn.net|Riot Games, Inc
        League of Legends (EU West)|RiotGames.LeagueOfLegends.EUW|A team-based game with over 140 champions to make epic plays with.|https://www.leagueoflegends.com/|lol.secure.dyn.riotcdn.net|Riot Games, Inc
        OpenRCT2|OpenRCT2.OpenRCT2|Open source re-implementation of RollerCoaster Tycoon 2|https://openrct2.io/download|github.com|OpenRCT2
        OpenTTD|OpenTTD.OpenTTD|OpenTTD is a transport simulation game based upon the popular game Transport Tycoon Deluxe, written by Chris Sawyer.|https://www.openttd.org/|cdn.openttd.org|OpenTTD
        SuperTuxKart|SuperTuxKart.SuperTuxKart|Arcade 3D racer with a variety of characters, tracks and modes|https://supertuxkart.net/|github.com|SuperTuxKart Team
        Endless Sky|EndlessSky.EndlessSky|A sandbox-style space exploration game.|https://endless-sky.github.io/|github.com|Endless Sky
        Ludusavi|mtkennerly.ludusavi|Backup tool for PC game saves|https://github.com/mtkennerly/ludusavi|github.com|mtkennerly
        AntiMicroX|AntiMicroX.antimicrox|Graphical program used to map keyboard buttons and mouse controls to a gamepad. Useful for playing games with no gamepad support.|https://github.com/AntiMicroX/antimicrox|github.com|Humanity
        MultiMC|MultiMC.MultiMC|A custom launcher for Minecraft that allows you to easily manage multiple installations of Minecraft at once|https://multimc.org/|files.multimc.org|MultiMC
        GDLauncher|GorillaDevs.GDLauncher|GDLauncher is simple, yet powerful Minecraft custom launcher with a strong focus on the user experience|https://gdevs.io|github.com|GorillaDevs
        r2modman|ebkr.r2modman|A simple and easy to use mod manager for several games using Thunderstore.|https://github.com/ebkr/r2modmanPlus|github.com|ebkr
        #Music and video
        VLC|VideoLAN.VLC|Free media player that plays almost any video and audio file.|https://www.videolan.org/vlc/|download.videolan.org|VideoLAN
        Spotify|Spotify.Spotify|Music and podcast streaming.|https://www.spotify.com/download/windows/|download.scdn.co|Spotify AB
        OBS Studio|OBSProject.OBSStudio|Free and open source software for video recording and live streaming.|https://obsproject.com/|github.com|OBS Project
        K-Lite Codec Pack Standard|CodecGuide.K-LiteCodecPack.Standard|A collection of DirectShow filters, VFW/ACM codecs, and tools.|https://codecguide.com/download_k-lite_codec_pack_standard.htm|files2.codecguide.com|KLCP
        MPC-HC|clsid2.mpc-hc|MPC-HC is an extremely light-weight, open source media player for Windows.|https://github.com/clsid2/mpc-hc|github.com|MPC-HC Team
        mpv.net|mpv.net|mpv.net is a media player for Windows with a modern GUI.|https://github.com/mpvnet-player/mpv.net|github.com|Frank Skare (stax76)
        PotPlayer|Daum.PotPlayer|Powerful multimedia player that supports a variety of different video codecs and formats.|https://potplayer.tv/|t1.daumcdn.net|Kakao Corp.
        foobar2000|PeterPawlowski.foobar2000|foobar2000 is an advanced freeware audio player for the Windows platform.|https://www.foobar2000.org/|www.foobar2000.org|Peter Pawlowski
        AIMP|AIMP.AIMP|AIMP is a freeware audio player.|https://www.aimp.ru|aimp.ru|Artem Izmaylov
        Audacity|Audacity.Audacity|The world’s most popular free software for recording and editing audio.|https://www.audacityteam.org/|github.com|Audacity
        HandBrake|HandBrake.HandBrake|HandBrake is a open-source tool, built by volunteers, for converting video from nearly any format to a selection of modern…|https://handbrake.fr/|github.com|The HandBrake Team
        Kdenlive|KDE.Kdenlive|Free and Open Source Video Editor.|https://kdenlive.org/|download.kde.org|KDE e.V.
        Shotcut|Meltytech.Shotcut|A free, open source, cross-platform video editor.|https://shotcut.org/|github.com|Meltytech
        OpenShot|OpenShot.OpenShot|An award-winning, open-source video editor.|https://www.openshot.org/download/|github.com|OpenShot Studios, LLC
        LosslessCut|ch.LosslessCut|LosslessCut aims to be the ultimate cross platform FFmpeg GUI.|https://losslesscut.app/|github.com|Chris Huang
        FFmpeg|Gyan.FFmpeg|A complete, cross-platform solution to record, convert and stream audio and video.|https://www.gyan.dev/ffmpeg/builds/|github.com|Gyan
        yt-dlp|yt-dlp.yt-dlp|A feature-rich command-line audio/video downloader.|https://github.com/yt-dlp/yt-dlp|github.com|yt-dlp
        MKVToolNix|MoritzBunkus.MKVToolNix|MKVToolNix is a set of tools to create, alter and inspect Matroska files under Linux, other Unices and Windows.|https://mkvtoolnix.download/|mkvtoolnix.download|Moritz Bunkus
        Plex|Plex.Plex|Plex is a global streaming media service and a client–server media player platform, made by Plex, Inc.|https://www.plex.tv/|downloads.plex.tv|Plex, Inc.
        Plex Media Server|Plex.PlexMediaServer|Helps you organize your media and stream it to your devices.|https://www.plex.tv/|downloads.plex.tv|Plex, Inc.
        Jellyfin Server|Jellyfin.Server|Jellyfin Server: The Free Software Media System.|https://jellyfin.org/|repo.jellyfin.org|The Jellyfin Project
        Jellyfin Media Player|Jellyfin.JellyfinMediaPlayer|Jellyfin Desktop Client based on Plex Media Player.|https://github.com/jellyfin/jellyfin-media-player|github.com|Jellyfin
        Kodi|XBMCFoundation.Kodi|A free and feature-rich media center for various operating systems, consoles and TVs.|https://kodi.tv/download/windows/|mirrors.kodi.tv|XBMC Foundation
        Stremio|Stremio.Stremio|Stremio is a modern media center that's a one-stop solution for your video entertainment.|https://www.stremio.com/|dl.strem.io|Smart Code Ltd
        iTunes|Apple.iTunes|iTunes offers the world’s best way to play — and add to — your collection of music, movies, TV shows, podcasts, audiobooks…|https://www.apple.com/itunes/|secure-appldnld.apple.com|Apple Inc.
        Streamlabs|Streamlabs.Streamlabs|Free and open source streaming software built on OBS and Electron.|https://streamlabs.com/streamlabs-live-streaming-software|slobs-cdn.streamlabs.com|General Workings, Inc.
        MuseScore|Musescore.Musescore|Create, play back and print beautiful sheet music with free and easy to use music notation software MuseScore.|https://musescore.org/en|github.com|MuseScore BVBA and Others
        LMMS|LMMS.LMMS|LMMS is a free cross-platform alternative to commercial programs like FL Studio®, which allow you to produce music with your…|https://lmms.io/download|github.com|LMMS Developers
        Voicemeeter|VB-Audio.Voicemeeter|A virtual audio mixer for any source and output.|https://vb-audio.com/Voicemeeter/index.htm|download.vb-audio.com|VB-Audio Software
        EarTrumpet|File-New-Project.EarTrumpet|A powerful volume control app for Windows.|https://eartrumpet.app|install.eartrumpet.app|File-New-Project
        MediaInfo|MediaArea.MediaInfo.GUI|A convenient unified display of the most relevant technical and tag data for video and audio files.|https://mediaarea.net/MediaInfo|mediaarea.net|MediaArea.net
        qBittorrent|qBittorrent.qBittorrent|Free and reliable P2P Bittorent client.|https://www.qbittorrent.org/|sourceforge.net|The qBittorrent project
        MPV|shinchiro.mpv|A free, open source, and cross-platform media player. Windows build by shinchiro, packaged natively.|https://github.com/shinchiro/mpv-winbuild-cmake|github.com|shinchiro
        SMPlayer|SMPlayer.SMPlayer|Free Media Player for Windows and Linux with Youtube support.|https://www.smplayer.info/|github.com|Ricardo Villalba
        MPC-BE|MPC-BE.MPC-BE|Media Player Classic - BE is a free and open source audio and video player for Windows.|https://sourceforge.net/projects/mpcbe|github.com|MPC-BE Team
        GOM Player|GOMLab.GOMPlayer|GOM Player is a free video player that supports file playback in more than 100 different video and audio formats, including AVI, MP4, MKV…|https://www.gomlab.com/en/gomplayer-media-player|cdn2.gomlab.com|GOM & Company
        Winamp|Winamp.Winamp|The legendary Winamp desktop player for Windows|https://www.winamp.com/|download.winamp.com|Winamp SA
        Clementine|Clementine.Clementine|multiplatform music player|https://github.com/clementine-player/Clementine|github.com|Clementine
        Dopamine|Digimezzo.Dopamine.3|Dopamine is an audio player which tries to make organizing and listening to music as simple and pretty as possible.|https://github.com/digimezzo/dopamine|github.com|Digimezzo
        Nora|Sandakan.Nora|An elegant music player built using Electron and React. Inspired by Oto Music for Android by Piyush Mamidwar.|https://github.com/Sandakan/Nora|github.com|Sandakan Nipunajith
        TIDAL|TIDALMusicAS.TIDAL|A global music streaming service with high fidelity sound, hi-def video quality, and expertly curated playlists.|https://offer.tidal.com/download|download.tidal.com|TIDAL Music AS
        Deezer|Deezer.Deezer|A French online music streaming service.|https://www.deezer.com/explore/download/|www.deezer.com|Deezer
        Amazon Music|Amazon.Music|Listen to music and podcasts from Amazon.|https://music.amazon.com/|d2j9xt6n9dg5d3.cloudfront.net|Amazon.com Services LLC
        MusicBrainz Picard|MusicBrainz.Picard|A cross-platform music tagger powered by the MusicBrainz database.|https://picard.musicbrainz.org/|data.musicbrainz.org|MusicBrainz
        Mp3tag|FlorianHeidenreich.Mp3tag|The universal tag editor and more...|https://www.mp3tag.de/en/|download.mp3tag.de|Florian Heidenreich
        Mixxx|Mixxx.Mixxx|Free and open source DJ software for Windows, macOS, and Linux|https://mixxx.org/download/|downloads.mixxx.org|Mixxx Project
        FxSound|FxSound.FxSound|Free open-source software to boost sound quality, volume, and bass. Including an equalizer, effects, and presets for customized audio.|https://www.fxsound.com/download|raw.githubusercontent.com|FxSound LLC
        Elgato Wave Link|Elgato.WaveLink|Wave Link gives you ultimate control of your Twitch stream, YouTube video or podcast audio.|https://www.elgato.com/s/downloads|edge.elgato.com|Corsair Memory, Inc.
        Shutter Encoder|PaulPacifico.ShutterEncoder|A converter designed by video editors. The professional compression tool accessible to all.|https://www.shutterencoder.com/|www.shutterencoder.com|Paul Pacifico
        MakeMKV|GuinpinSoft.MakeMKV|MakeMKV is your one-click solution to convert video that you own into free and patents-unencumbered format that can be played everywhere.|https://www.makemkv.com/|www.makemkv.com|GuinpinSoft inc
        Avidemux|Avidemux.Avidemux|Avidemux is a simple platform video editor for Linux, Windows and Mac OS X.|https://avidemux.sourceforge.net/|github.com|Avidemux
        Parabolic|Nickvision.Parabolic|Download web video and audio|https://github.com/NickvisionApps/Parabolic|github.com|Nickvision
        Subtitle Edit|Nikse.SubtitleEdit|Subtitle Edit is a free and open source editor for video subtitles.|https://github.com/SubtitleEdit/subtitleedit|github.com|Nikse
        Aegisub|Aegisub.Aegisub|Cross-platform advanced subtitle editor|https://aegisub.org/downloads/|github.com|Aegisub Team
        Screenbox|Starpine.Screenbox|Screenbox is a modern media player for all your devices, with support for a wide range of file formats.|https://github.com/huynhsontung/Screenbox|github.com|Tung Huynh
        Tautulli|Tautulli.Tautulli|A Python based monitoring and tracking tool for Plex Media Server.|https://github.com/Tautulli/Tautulli|github.com|Tautulli
        Sonarr|TeamSonarr.Sonarr|Sonarr is a PVR for Usenet and BitTorrent users. It can monitor multiple RSS feeds for new episodes of your favorite shows and will grab…|https://github.com/Sonarr/Sonarr/releases/tag/v4.0.6.1805|github.com|Team Sonarr
        Radarr|TeamRadarr.Radarr|Radarr is a movie collection manager for Usenet and BitTorrent users.|https://github.com/Radarr/Radarr/releases/tag/v6.0.4.10291|github.com|Team Radarr
        Prowlarr|TeamProwlarr.Prowlarr|Prowlarr is an indexer manager/proxy built on the popular *arr .net/reactjs base stack to integrate with your various PVR apps.|https://github.com/Prowlarr/Prowlarr/releases/tag/v2.7.0.5723|github.com|Team Prowlarr
        Lidarr|TeamLidarr.Lidarr|Looks and smells like Sonarr but made for music.|https://lidarr.audio/|github.com|Team Lidarr
        Spotube|KRTirtho.Spotube|Open source, plugin powered music streaming client|https://spotube.org|github.com|Team Spotube
        Nuclear|nukeop.nuclear|Streaming music player that finds free music for you.|https://github.com/nukeop/nuclear|github.com|nukeop
        YouTube Music|th-ch.YouTubeMusic|YouTube Music Desktop App bundled with custom plugins (and built-in ad blocker / downloader)|https://github.com/th-ch/youtube-music|github.com|th-ch
        #Images and design
        GIMP|GIMP.GIMP.3|Free image editor for photo retouching and composition.|https://www.gimp.org/downloads/|download.gimp.org|The GIMP Team
        Paint.NET|dotPDN.PaintDotNet|An image and photo editing software for PCs that run Windows.|https://getpaint.net/|github.com|dotPDN LLC
        Krita|KDE.Krita|Krita is a professional FREE and open source painting program.|https://krita.org/|download.kde.org|Krita Foundation
        Inkscape|Inkscape.Inkscape|A professional vector graphics software which runs on Linux, macOS and Windows desktop computers.|https://inkscape.org/release/|media.inkscape.org|Inkscape
        Blender|BlenderFoundation.Blender|Free and Open 3D Creation Software.|https://www.blender.org/|download.blender.org|Blender Foundation
        IrfanView|IrfanSkiljan.IrfanView|Fast and compact image viewer and converter.|https://www.irfanview.com/|download.fileforum.com|Irfan Skiljan
        XnView MP|XnSoft.XnViewMP|Professional Image Viewer & Photo Management.|https://www.xnview.com/en/xnviewmp/|download.xnview.com|Pierre-e Gougelet
        ImageGlass|DuongDieuPhap.ImageGlass|A lightweight, versatile image viewer.|https://imageglass.org/|github.com|Duong Dieu Phap
        ShareX|ShareX.ShareX|Screen capture, file sharing and productivity tool.|https://getsharex.com/|github.com|ShareX Team
        Greenshot|Greenshot.Greenshot|A light-weight screenshot software tool for Windows.|https://getgreenshot.org/|github.com|Greenshot
        Flameshot|Flameshot.Flameshot|Powerful yet simple to use screenshot software.|https://flameshot.org/|github.com|flameshot-org
        Lightshot|Skillbrains.Lightshot|The fastest way to take a customizable screenshot.|https://app.prntscr.com/en|updater.prntscr.com|Skillbrains
        ScreenToGif|NickeManarin.ScreenToGif|Screen, webcam and sketchboard recorder with an integrated editor.|https://www.screentogif.com/|github.com|Nicke Manarin
        darktable|darktable.darktable|Photography workflow application and raw developer.|https://www.darktable.org/|github.com|darktable team
        RawTherapee|RawTherapee.RawTherapee|A free, cross-platform raw image processing program.|https://www.rawtherapee.com/downloads/|github.com|rawtherapee.com
        digiKam|KDE.digiKam|Professional Photo Management with the Power of Open Source.|https://www.digikam.org/|download.kde.org|The digiKam team
        FreeCAD|FreeCAD.FreeCAD|A general purpose open source parametric 3D CAD modeler.|https://www.freecad.org/downloads.php|github.com|FreeCAD Team
        LibreCAD|LibreCAD.LibreCAD|LibreCAD is a cross-platform 2D CAD program written in C++11 using the Qt framework.|https://librecad.org/|github.com|LibreCAD Team
        OpenSCAD|OpenSCAD.OpenSCAD|OpenSCAD is software for creating solid 3D CAD objects.|https://openscad.org/|files.openscad.org|The OpenSCAD Developers
        UltiMaker Cura|Ultimaker.Cura|3D printer / slicing GUI built on top of the Uranium framework.|https://ultimaker.com/software/ultimaker-cura|github.com|UltiMaker
        PrusaSlicer|Prusa3D.PrusaSlicer|An Open Source 3D model slicer.|https://www.prusa3d.com/prusaslicer/|github.com|Prusa Research
        OrcaSlicer|SoftFever.OrcaSlicer|G-code generator for 3D printers (Bambu, Prusa, Voron, VzBot, RatRig, Creality, etc.).|https://orcaslicer.com/|github.com|SoftFever
        Figma|Figma.Figma|The Collaborative Interface Design Tool.|https://www.figma.com/downloads/|desktop.figma.com|Figma, Inc.
        draw.io|JGraph.Draw|A diagramming desktop app based on Electron that wraps the core draw.io editor.|https://github.com/jgraph/drawio-desktop|github.com|JGraph
        Upscayl|Upscayl.Upscayl|A powerful image upscaling tool that uses advanced AI technology to enhance your images.|https://upscayl.org/download|github.com|Nayam Amarshe
        Canva|Canva.Canva|Canva is a graphic design platform, used to create social media graphics, presentations, posters, documents and other visual content.|https://www.canva.com/|desktop-release.canva.com|Canva Pty Ltd
        Pinta|Pinta.Pinta|Simple GTK# Paint Program|https://github.com/PintaProject/Pinta|github.com|Pinta Community
        nomacs|nomacs.nomacs|nomacs is a free, open source image viewer, which supports multiple platforms.|https://nomacs.org/|github.com|TU Wien
        qimgv|easymodo.qimgv|Image viewer. Fast, easy to use. Optional video support.|https://github.com/easymodo/qimgv|github.com|easymodo
        JPEGView|sylikc.JPEGView|Fork of JPEGView by David Kleiner - fast and highly configurable viewer/editor for images with a minimal GUI.|https://github.com/sylikc/jpegview|github.com|Kevin M (sylikc)
        Scribus|Scribus.Scribus|Open Source Desktop Publishing|https://www.scribus.net/|sourceforge.net|The Scribus Team
        MyPaint|MyPaint.MyPaint|MyPaint is a simple drawing and painting program that works well with Wacom-style graphics tablets.|https://github.com/mypaint/mypaint|github.com|Martin Renold and the MyPaint Development Team
        Pixelorama|OramaInteractive.Pixelorama|Unleash your creativity with Pixelorama, a powerful and accessible open-source pixel art multitool.|https://orama-interactive.itch.io/pixelorama|github.com|Orama Interactive
        Blockbench|JannisX11.Blockbench|Blockbench - A boxy 3D model editor.|https://www.blockbench.net/|github.com|JannisX11
        MeshLab|CNRISTI.MeshLab|The open source mesh processing system|https://www.meshlab.net/|github.com|Paolo Cignoni - VCG - ISTI - CNR
        Sweet Home 3D|eTeks.SweetHome3D|A free interior design application that helps you draw the plan of your house, arrange furniture on it and visit the results in 3D.|https://www.sweethome3d.com/|sourceforge.net|Space Mushrooms
        KiCad|KiCad.KiCad|A Cross Platform and Open Source Electronics Design Automation Suite|https://www.kicad.org/download/windows/|github.com|KiCad
        LightBurn|LightBurnSoftware.LightBurn|LightBurn is layout, editing, and control software for your laser cutter.|https://lightburnsoftware.com/|release.lightburnsoftware.com|LightBurn Software
        Bambu Studio|Bambulab.Bambustudio|Bambu Studio is a cutting-edge, feature-rich slicing software.|https://github.com/bambulab/BambuStudio|github.com|Bambulab
        Creality Print|Creality.CrealityPrint|A self-developed Fused deposition modeling slicing software produced by Creality.|https://www.creality.com/pages/download-software|github.com|Creality
        Lunacy|Icons8.Lunacy|Free design software that keeps your flow with AI tools and built-in graphics|https://icons8.com/lunacy|lcdn.icons8.com|Icons8
        ImageMagick|ImageMagick.ImageMagick|A free, open-source software suite for editing and manipulating digital images|https://imagemagick.org/|github.com|ImageMagick Studio LLC
        Caesium|SaeraSoft.CaesiumImageCompressor|Compress your pictures up to 90% without visible quality loss.|https://saerasoft.com/caesium|github.com|SaeraSoft
        ksnip|ksnip.ksnip|Ksnip is a Qt-based cross-platform screenshot tool that provides many annotation features for your screenshots.|https://github.com/ksnip/ksnip|github.com|ksnip
        NAPS2|Cyanfish.NAPS2|Scan documents to PDF and other file types, as simply as possible.|https://www.naps2.com/|github.com|NAPS2 Software
        IrfanView Plugins|IrfanSkiljan.IrfanView.PlugIns|Additional plugins for IrfanView, an image viewer, editor, organiser and converter program|https://www.irfanview.com/|download.fileforum.com|Irfan Skiljan
        #Office and documents
        LibreOffice|TheDocumentFoundation.LibreOffice|Free office suite for documents, spreadsheets and presentations.|https://www.libreoffice.org/|download.documentfoundation.org|The Document Foundation
        ONLYOFFICE|ONLYOFFICE.DesktopEditors|All the tools you need to work with text documents, spreadsheets, presentations, and fillable forms on Windows, Linux, and macOS.|https://www.onlyoffice.com/en/desktop.aspx|github.com|Ascensio System SIA
        WPS Office|Kingsoft.WPSOffice|A free office suite fully compatible with Microsoft Office.|https://www.wps.com/office/windows/|wdl1.pcfg.cache.wpscdn.com|Kingsoft Corp.
        Microsoft 365|Microsoft.Office|Word, Excel, PowerPoint and the other Microsoft 365 apps. A subscription is needed.|https://www.office.com/|officecdn.microsoft.com|Microsoft Corporation
        Adobe Acrobat Reader|Adobe.Acrobat.Reader.64-bit|The free global standard for reliably viewing, printing, signing, and commenting on PDF documents.|https://get.adobe.com/reader/|ardownload3.adobe.com|Adobe
        SumatraPDF|SumatraPDF.SumatraPDF|SumatraPDF is a multi-format (PDF, EPUB, MOBI, CBZ, CBR, FB2, CHM, XPS, DjVu) reader for Windows.|https://github.com/sumatrapdfreader/sumatrapdf|www.sumatrapdfreader.org|Krzysztof Kowalczyk
        Foxit PDF Reader|Foxit.FoxitReader|Industry’s most powerful PDF Reader Solution.|https://www.foxitsoftware.com/pdf-reader/|cdn01.foxitsoftware.com|Foxit Software Inc.
        PDF24 Creator|geeksoftwareGmbH.PDF24Creator|A free and easy to use PDF solution with many features.|https://www.pdf24.org/en/|download.pdf24.org|geek software GmbH
        PDFsam Basic|PDFsam.PDFsam|A free, open source, multi-platform software designed to split, merge, extract pages, mix and rotate PDF files.|https://pdfsam.org/pdfsam-basic/|github.com|Sober Lemur S.r.l.
        Okular|KDE.Okular|The Universal Document Viewer.|https://okular.kde.org/|cdn.kde.org|KDE e.V.
        Calibre|calibre.calibre|calibre is the one stop solution to all your e-book needs.|https://calibre-ebook.com/|download.calibre-ebook.com|Kovid Goyal
        Obsidian|Obsidian.Obsidian|Obsidian is the private and flexible writing app that adapts to the way you think.|https://obsidian.md/|github.com|Obsidian
        Notion|Notion.Notion|A new tool that blends your everyday work apps into one. It's the all-in-one workspace for you and your team.|https://www.notion.com/|desktop-release.notion-static.com|Notion Labs, Inc
        Joplin|Joplin.Joplin|Joplin is an open source note-taking app. Capture your thoughts and securely access them from any device.|https://joplinapp.org/|github.com|Laurent Cozic
        Logseq|Logseq.Logseq|A privacy-first, open-source platform for knowledge management and collaboration.|https://logseq.com/|github.com|Logseq
        Evernote|Evernote.Evernote|Remember everything and tackle any project with your notes, tasks, and schedule all in one place.|https://evernote.com/download|win.desktop.evernote.com|Evernote Corporation
        Standard Notes|StandardNotes.StandardNotes|An end-to-end encrypted notes app for digitalists and professionals.|https://standardnotes.com/|github.com|Standard Notes
        Zotero|DigitalScholar.Zotero|Your personal research assistant.|https://www.zotero.org/|download.zotero.org|Corporation for Digital Scholarship
        Anki|Anki.Anki|Powerful and intelligent flash cards.|https://apps.ankiweb.net/|github.com|Anki
        Xmind|Xmind.Xmind|A full-featured Swiss Army Knife for your brain.|https://xmind.app/|www.xmind.app|XMIND LTD.
        DeepL|DeepL.DeepL|Translate everywhere with DeepL.|https://www.deepl.com/en/app|appdownload.deepl.com|DeepL SE
        Todoist|Doist.Todoist|Become focused, organized, and calm with Todoist. The world’s #1 task manager and to-do list app.|https://todoist.com/|electron-dl.todoist.net|Doist
        OpenOffice|Apache.OpenOffice|The Free and Open Productivity Suite|https://www.openoffice.org/|downloads.apache.org|Apache Software Foundation
        PDF-XChange Editor|TrackerSoftware.PDF-XChangeEditor|The smallest, fastest and most feature-rich free PDF viewer/editor on the market.|https://www.pdf-xchange.com/product/pdf-xchange-editor|downloads.pdf-xchange.com|PDF-XChange Co Ltd.
        PDFgear|PDFgear.PDFgear|Read, edit, convert, merge, and sign PDF files completely free.|https://www.pdfgear.com/|downloadfiles.pdfgear.com|PDFgear
        Stirling PDF|StirlingTools.StirlingPDF|A locally hosted one-stop shop for all your PDF needs|https://github.com/Stirling-Tools/Stirling-PDF|github.com|Stirling-Software
        Xournal++|Xournal++.Xournal++|Take handwritten notes with ease.|https://xournalpp.github.io/|github.com|The Xournal++ Team
        MarkText|MarkText.MarkText|A simple and elegant Markdown editor focused on speed and usability.|https://github.com/marktext|github.com|Jocs
        Zettlr|Zettlr.Zettlr|Your one-stop publication workbench|https://www.zettlr.com/|github.com|Hendrik Erz
        AFFiNE|ToEverything.AFFiNE|A privacy-focused, local-first, open-source, and ready-to-use alternative for Notion & Miro.|https://github.com/toeverything/AFFiNE|github.com|AFFiNE
        AppFlowy|AppFlowy.AppFlowy|The Open Source Alternative To Notion.|https://github.com/AppFlowy-IO/AppFlowy|github.com|AppFlowy-IO
        Trilium Notes|TriliumNext.Notes|Build your personal knowledge base with TriliumNext Notes|https://github.com/TriliumNext/Notes|github.com|TriliumNext Notes Team
        SiYuan|B3log.SiYuan|The next generation PKM system, your digital garden|https://b3log.org/siyuan/en|github.com|Yunnan Liandi Technology Co., Ltd.
        Simplenote|Automattic.Simplenote|Simplenote is an easy way to keep notes, lists, ideas and more. Your notes stay in sync with all your devices for free.|https://simplenote.com/|github.com|Automattic, Inc.
        Notesnook|Streetwriters.Notesnook|A fully end-to-end encrypted note taking alternative to Evernote.|https://notesnook.com/|github.com|Streetwriters
        QOwnNotes|pbek.QOwnNotes|QOwnNotes is the open source notepad with markdown support and todo list manager|https://github.com/pbek/QOwnNotes|github.com|pbek
        CherryTree|Giuspen.Cherrytree|A hierarchical note taking application, featuring rich text and syntax highlighting, storing data in a single xml or sqlite file.|https://www.giuspen.com/cherrytree|github.com|Giuseppe Penone
        Zim|Zimwiki.Zim|Zim is a graphical text editor used to maintain a collection of wiki pages.|https://zim-wiki.org/downloads.html|zim-wiki.org|Jaap Karssenberg
        ClickUp|ClickUp.ClickUp|Productivity platform for tasks, docs, goals, and chat.|https://clickup.com/download|download.todesktop.com|ClickUp
        Asana|Asana.Asana|Manage your team’s work, projects, & tasks online|https://asana.com/download|desktop-downloads.asana.com|Asana, Inc.
        TickTick|Appest.TickTick|To-Do List & Calendar|https://www.ticktick.com/|download.ticktick.app|Appest.com
        GnuCash|GnuCash.GnuCash|Personal and small-business financial-accounting software|https://www.gnucash.org/|github.com|GnuCash Development Team
        JabRef|JabRef.JabRef|A free reference manager that helps you to discover, collect, organize and cite your scholarly literature and research in an efficient way.|https://www.jabref.org/|github.com|JabRef
        TeXstudio|TeXstudio.TeXstudio|TeXstudio is a fully featured LaTeX editor. Our goal is to make writing LaTeX documents as easy and comfortable as possible.|https://www.texstudio.org/|github.com|Benito van der Zander
        TeXmaker|Texmaker.Texmaker|Free cross-platform LaTeX editor since 2003.|https://www.xm1math.net/texmaker/|www.xm1math.net|Texmaker
        Freeplane|Freeplane.Freeplane|Free mind mapping and knowledge building software|https://docs.freeplane.org/|sourceforge.net|Open source
        Grammarly|Grammarly.Grammarly|Compose bold, clear, mistake-free writing with Grammarly’s new AI-powered desktop Windows app.|https://www.grammarly.com/desktop/windows|download-windows.grammarly.com|Grammarly
        Koodo Reader|AppByTroye.KoodoReader|All-in-one ebook reader|https://www.koodoreader.com/|dl.koodoreader.com|App by Troye
        Stellarium|Stellarium.Stellarium|A free open source planetarium for your computer.|https://stellarium.org/|github.com|Stellarium team
        Google Earth Pro|Google.EarthPro|The world's most detailed globe|https://www.google.com/earth/about/|dl.google.com|Google
        QGIS|OSGeo.QGIS|A Free and Open Source Geographic Information System (GIS)|https://www.qgis.org/|qgis.org|QGIS.org
        #Utilities
        7-Zip|7zip.7zip|A file archiver with a high compression ratio.|https://7-zip.org/download.html|github.com|Igor Pavlov
        WinRAR|RARLab.WinRAR|Compress, Encrypt, Package and Backup with only one utility.|https://www.win-rar.com/|www.rarlab.com|win.rar GmbH
        NanaZip|M2Team.NanaZip|The 7-Zip derivative intended for the modern Windows experience.|https://github.com/M2Team/NanaZip|github.com|Kenji Mouri
        PeaZip|Giorgiotani.Peazip|A free file archiver utility and rar extractor for Windows and Linux, work with 200+ archive types and variants, handle…|https://peazip.github.io/|github.com|Giorgio Tani
        Notepad++|Notepad++.Notepad++|Notepad++ is a free source code editor that supports several languages.|https://notepad-plus-plus.org/|github.com|Notepad++ Team
        PowerToys|Microsoft.PowerToys|Microsoft PowerToys is a set of utilities for power users to tune and streamline their Windows experience for greater productivity.|https://github.com/microsoft/PowerToys|github.com|Microsoft Corporation
        Everything|voidtools.Everything|Locate files and folders by name instantly.|https://www.voidtools.com/|www.voidtools.com|voidtools
        TreeSize Free|JAMSoftware.TreeSize.Free|Every hard disk is too small if you just wait long enough. TreeSize Free tells you where precious disk space has gone.|https://www.jam-software.com/treesize_free|downloads.jam-software.de|JAM Software
        WinDirStat|WinDirStat.WinDirStat|WinDirStat is a disk usage statistics viewer and cleanup tool for various versions of Microsoft Windows.|https://github.com/windirstat/windirstat/releases/|github.com|The WinDirStat Team
        WizTree|AntibodySoftware.WizTree|WizTree is a hard drive disk space analyser similar to WinDirStat but is MUCH faster.|https://diskanalyzer.com/|diskanalyzer.com|Antibody Software
        Rufus|Rufus.Rufus|A utility that helps format and create bootable USB flash drives, such as USB keys/pendrives, memory sticks, etc.|https://rufus.ie/|github.com|pbatard
        Ventoy|Ventoy.Ventoy|Ventoy is an open source tool to create bootable USB drive for ISO/WIM/IMG/VHD(x)/EFI files.|https://www.ventoy.net/|github.com|Ventoy
        balenaEtcher|Balena.Etcher|Flash OS images to SD cards & USB drives, safely and easily.|https://etcher.balena.io/|github.com|Balena Ltd.
        Raspberry Pi Imager|RaspberryPiFoundation.RaspberryPiImager|Raspberry Pi Imager is the quick and easy way to install Raspberry Pi OS and other operating systems to a microSD card, ready…|https://github.com/raspberrypi/rpi-imager/|github.com|Raspberry Pi Ltd
        Flow Launcher|Flow-Launcher.Flow-Launcher|Keystroke launcher for Windows to search, manage and launch files, folders bookmarks, websites and more.|https://github.com/Flow-Launcher/Flow.Launcher|github.com|Flow-Launcher Team
        AutoHotkey|AutoHotkey.AutoHotkey|Macro-creation and automation-oriented scripting utility for Windows.|https://www.autohotkey.com/|github.com|AutoHotkey Foundation LLC
        Ditto|Ditto.Ditto|Ditto is an extension to the Windows Clipboard.|https://sabrogden.github.io/Ditto/|github.com|Scott Brogden
        QuickLook|QL-Win.QuickLook|Bring macOS “Quick Look” feature to Windows.|https://github.com/QL-Win/QuickLook|github.com|Paddy Xu
        TeraCopy|CodeSector.TeraCopy|Copy your files faster and more securely.|https://codesector.com/teracopy|codesector.com|Code Sector
        Total Commander|Ghisler.TotalCommander|Total Commander is a modern file manager with plugin support in the classic 2-window style of the DOS era.|https://www.ghisler.com/|totalcommander.ch|Ghisler Software GmbH
        Double Commander|alexx2000.DoubleCommander|Free cross platform open source file manager with two panels side by side.|https://doublecmd.sourceforge.io/|github.com|Alexander Koblov
        Files|FilesCommunity.Files|A modern file manager that helps users organize their files and folders.|https://github.com/files-community/Files|cdn.files.community|Files Community
        ExplorerPatcher|valinet.ExplorerPatcher|Changes the Windows 11 taskbar and Explorer back to the classic style.|https://github.com/valinet/ExplorerPatcher|github.com|VALINET Solutions SRL
        Open-Shell|Open-Shell.Open-Shell-Menu|A collection of utilities bringing back classic features to Windows.|https://open-shell.github.io/Open-Shell-Menu/|github.com|The Open-Shell Team
        Rainmeter|Rainmeter.Rainmeter|Desktop Customization Tool.|https://www.rainmeter.net/|github.com|Rainmeter
        TranslucentTB|CharlesMilette.TranslucentTB|A lightweight utility that makes the Windows taskbar translucent/transparent.|https://github.com/TranslucentTB/TranslucentTB|github.com|Charles Milette
        ModernFlyouts|ModernFlyouts.ModernFlyouts|This application will replace the default audio/airplane/brightness flyouts found in Windows shown when the volume or…|https://github.com/ModernFlyouts-Community/ModernFlyouts|github.com|Sam G
        f.lux|flux.flux|Software to warm up your computer display at night, to match your indoor lighting.|https://justgetflux.com/|justgetflux.com|f.lux Software LLC
        LocalSend|LocalSend.LocalSend|Share files to nearby devices. Free, open source, cross-platform. An open source cross-platform alternative to AirDrop.|https://localsend.org/|github.com|Tien Do Nam
        Syncthing|Syncthing.Syncthing|Open Source Continuous File Synchronization.|https://github.com/syncthing/syncthing|github.com|The Syncthing Authors
        KDE Connect|KDE.KDEConnect|Connect various devices (Windows, Linux, Android, etc.) to transfer files, share clipboards, remote view and control, see…|https://kdeconnect.kde.org/|download.kde.org|KDE e.V.
        Unified Remote|UnifiedIntents.UnifiedRemote|Turn your smartphone into a universal remote control.|https://www.unifiedremote.com/download|www.unifiedremote.com|Unified Intents AB
        UniGetUI|Devolutions.UniGetUI|The Graphical Interface for your package managers.|https://devolutions.net/unigetui/|cdn.devolutions.net|Devolutions Inc.
        Bulk Crap Uninstaller|Klocman.BulkCrapUninstaller|Bulk program uninstaller with advanced automation.|https://www.bcuninstaller.com/|github.com|Marcin Szeniak
        Revo Uninstaller|RevoUninstaller.RevoUninstaller|Revo Uninstaller helps you to uninstall software and remove unwanted programs easily.|https://www.revouninstaller.com/products/revo-uninstaller-free/|revouninstaller.b-cdn.net|VS Revo Group, Ltd.
        Display Driver Uninstaller|Wagnardsoft.DisplayDriverUninstaller|Display Driver Uninstaller is a driver removal utility that can help you completely uninstall AMD/NVIDIA/INTEL graphics card…|https://www.wagnardsoft.com/display-driver-uninstaller-ddu|www.wagnardsoft.com|Wagnardsoft
        Windows Terminal|Microsoft.WindowsTerminal|The new Windows Terminal, a tabbed command line experience for Windows.|https://docs.microsoft.com/windows/terminal|github.com|Microsoft Corporation
        NVCleanstall|TechPowerUp.NVCleanstall|NVCleanstall lets you customize the NVIDIA GeForce Driver package by removing components that you don't need (or want).|https://www.techpowerup.com/download/techpowerup-nvcleanstall/|closest-dl.techpowerup.com|TechPowerUp
        Sysinternals Suite|Microsoft.Sysinternals.Suite|Sysinternals Suite is a bundle of the Sysinternals utilities including Process Explorer, Process Monitor, Sysmon, Autoruns…|https://learn.microsoft.com/en-us/sysinternals/downloads/sysinternals-suite|download.sysinternals.com|Sysinternals
        Unlocker LockHunter|CrystalRich.LockHunter|A foolproof file unlocker|https://lockhunter.com/|lockhunter.com|Crystal Rich Ltd
        Process Explorer|Microsoft.Sysinternals.ProcessExplorer|Process Explorer shows you information about which handles and DLLs processes have opened or loaded.|https://learn.microsoft.com/en-us/sysinternals/downloads/process-explorer|download.sysinternals.com|Sysinternals
        Autoruns|Microsoft.Sysinternals.Autoruns|This utility shows you what programs are configured to run during system bootup or login.|https://learn.microsoft.com/en-us/sysinternals/downloads/autoruns|download.sysinternals.com|Sysinternals
        System Informer|WinsiderSS.SystemInformer|System Informer is a free, powerful, multi-purpose tool that helps you monitor system resources, debug software and detect malware.|https://system-informer.com/|github.com|Winsider Seminars & Solutions, Inc.
        CCleaner|Piriform.CCleaner|CCleaner for PC helps you clean up your Windows computer, optimize performance, and maintain your online privacy.|https://www.ccleaner.com/ccleaner|bits.avcdn.net|Piriform
        Czkawka|qarmin.czkawka.gui|Multi functional app to find duplicates, empty folders, similar images etc.|https://github.com/qarmin/czkawka|github.com|Rafał Mikrut
        dupeGuru|DupeGuru.DupeGuru|dupeGuru is a cross-platform (Linux, OS X, Windows) GUI tool to find duplicate files in a system|https://dupeguru.voltaicideas.net|github.com|Hardcoded Software
        AllDup|MTSD.AllDup|Duplicate File Remover|https://www.alldup.info/|www.alldup.info|MTSD
        AOMEI Partition|AOMEI.PartitionAssistant|Safely partition and manage your hard disks without any data loss.|https://www.aomeitech.com/aomei-partition-assistant.html|www.aomeiget.com|AOMEI International Network Limited.
        MiniTool Partition|MiniTool.PartitionWizard.Free|MiniTool Partition Wizard Free helps users to repartition hard drive, format partition, check file system, align SSD partition, measure SSD…|https://www.partitionwizard.com/free-partition-manager.html|cdn2.minitool.com|MiniTool Software Limited
        CopyQ|hluk.CopyQ|Clipboard manager with advanced features|https://github.com/hluk/CopyQ|github.com|Lukas Holecek
        Clipboard Fusion|BinaryFortress.ClipboardFusion|Supercharge Your Clipboard|https://www.clipboardfusion.com/|binaryfortressdownloads.com|Binary Fortress Software
        DisplayFusion|BinaryFortress.DisplayFusion|DisplayFusion will make your multi-monitor life much easier!|https://www.displayfusion.com/|binaryfortressdownloads.com|Binary Fortress Software
        Twinkle Tray|xanderfrangos.twinkletray|Easily manage the brightness of your monitors in Windows from the system tray|https://github.com/xanderfrangos/twinkle-tray|github.com|Xander Frangos
        Lively Wallpaper|rocksdanister.LivelyWallpaper|Free and open-source software that allows users to set animated desktop wallpapers and screensavers.|https://github.com/rocksdanister/lively|github.com|rocksdanister
        Nilesoft Shell|Nilesoft.Shell|Powerful context menu manager for Windows File Explorer.|https://nilesoft.org/|nilesoft.org|Nilesoft
        StartAllBack|StartIsBack.StartAllBack|Fully integrates with Windows 11 and provides original Windows taskbar and start menu, as well as many other essential shell enhancements.|https://www.startallback.com/|startisback.sfo3.cdn.digitaloceanspaces.com|startisback.com
        Windhawk|RamenSoftware.Windhawk|The customization marketplace for Windows programs|https://windhawk.net/|github.com|Ramen Software
        AltSnap|AltSnap.AltSnap|Easily drag windows when pressing the alt key. Unofficial fork of AltDrag from Stefan Sundin.|https://github.com/RamonUnch/AltSnap|github.com|Raymond Gillibert
        GlazeWM|glzr-io.glazewm|GlazeWM is a tiling window manager for Windows inspired by i3wm.|https://github.com/glzr-io/glazewm|github.com|Glzr Software Pte. Ltd.
        Ueli|OliverSchwendener.ueli|This is a keystroke launcher for Windows and macOS.|https://www.ueli.app/|github.com|Oliver Schwendener
        AutoIt|AutoIt.AutoIt|A freeware BASIC-like scripting language designed for automating the Windows GUI and general scripting.|https://www.autoitscript.com/|www.autoitscript.com|AutoIt Team
        Espanso|Espanso.Espanso|A Privacy-first, Cross-platform Text Expander|https://espanso.org/|github.com|Federico Terzi
        Barrier|DebaucheeOpenSourceGroup.Barrier|Barrier is open-source KVM software|https://github.com/debauchee/barrier|github.com|Debauchee Open Source Group
        Deskflow|Deskflow.Deskflow|Deskflow lets you share one mouse and keyboard between multiple computers on Windows, macOS and Linux.|https://github.com/deskflow/deskflow|github.com|Deskflow
        Input Leap|input-leap.input-leap|Input Leap is open-source KVM software|https://github.com/input-leap/input-leap|github.com|input-leap
        scrcpy|Genymobile.scrcpy|Display and control your Android device|https://github.com/Genymobile/scrcpy|github.com|Genymobile
        grepWin|StefansTools.grepWin|Regular expression search and replace for Windows.|https://tools.stefankueng.com/grepWin.html|github.com|Stefans Tools
        SophiApp Script|TeamSophia.SophiaScript|The most powerful PowerShell module on GitHub for Windows 10 and Windows 11 fine-tuning and tweaking|https://github.com/farag2/Sophia-Script-for-Windows|github.com|Team Sophia
        Patch My PC|PatchMyPC.PatchMyPC|Easily Install and Update Apps on Your Home PC|https://patchmypc.com/product/home-updater/|homeupdater.patchmypc.com|Patch My PC
        Process Lasso|BitSum.ProcessLasso|Real-Time CPU Optimization and Automation|https://bitsum.com/|dl.bitsum.com|Bitsum
        #Cloud and backup
        Google Drive|Google.GoogleDrive|Safely store your files and access them from any device.|https://workspace.google.com/products/drive/|dl.google.com|Google LLC
        Dropbox|Dropbox.Dropbox|Organize all your team's content, tune out distractions, and get everyone coordinated with the world's first smart workspace.|https://www.dropbox.com/|edge.dropboxstatic.com|Dropbox, Inc.
        OneDrive|Microsoft.OneDrive|Keep your files and memories protected, up to date, and easily accessible across all your devices.|https://www.microsoft.com/microsoft-365/onedrive/download|oneclient.sfx.ms|Microsoft Corporation
        MEGA|Mega.MEGASync|Easy automated synchronisation between your computer and your MEGA cloud.|https://mega.nz/sync|mega.nz|Mega Limited
        Nextcloud|Nextcloud.NextcloudDesktop|The Nextcloud Desktop Client is a tool to synchronize files from Nextcloud Server with your computer.|https://nextcloud.com/|github.com|Nextcloud GmbH
        Proton Drive|Proton.ProtonDrive|Free secure cloud storage.|https://proton.me/drive|proton.me|Proton AG
        pCloud Drive|pCloudAG.pCloudDrive|pCloud is a file hosting service (also called cloud storage, or online storage), founded in Switzerland in 2013.|https://www.pcloud.com/download-free-online-cloud-file-storage.html|partner.pcloud.com|pCloud AG
        Filen|FilenCloud.FilenSync|Sync files and folders to all devices connected to your account.|https://filen.io|cdn.filen.io|Filen Cloud Dienste UG
        Cryptomator|Cryptomator.Cryptomator|Encryption made easy and optimized for the cloud.|https://cryptomator.org/|github.com|Skymatic GmbH
        Duplicati|Duplicati.Duplicati|Duplicati is a free, open source, backup client that securely stores encrypted, incremental, compressed backups on cloud…|https://www.duplicati.com/|github.com|Duplicati Team
        Veeam Agent|Veeam.VeeamAgent|FREE backup solution for Windows-based servers, desktops and laptops.|https://www.veeam.com/products/free/microsoft-windows.html|download2.veeam.com|Veeam
        Box|Box.Box|Apps for secure file sharing and collaboration from anywhere|https://www.box.com/|e3.boxcdn.net|Box, Inc.
        iCloud|Apple.iCloud|With iCloud for Windows, you can access your photos, videos, mail, calendar, files, and other important information on your Windows PC.|https://support.apple.com/103232|updates.cdn-apple.com|Apple Inc.
        ownCloud|ownCloud.ownCloudDesktop|Desktop Syncing Client for ownCloud|https://owncloud.com/desktop-app/|download.owncloud.com|ownCloud GmbH
        Seafile|Seafile.Seafile|Seafile desktop client|https://www.seafile.com/en/download/|sos-ch-dk-2.exo.io|HaiWenHuZhi ltd.
        Internxt|Internxt.Drive|Syncing, backing up, and sharing your files in total privacy couldn’t be easier.|https://internxt.com/drive|github.com|Internxt
        SyncTrayzor|SyncTrayzor.SyncTrayzor|Windows tray utility / filesystem watcher / launcher for syncthing|https://github.com/canton7/SyncTrayzor|github.com|SyncTrayzor
        rclone|Rclone.Rclone|Rclone ("rsync for cloud storage") is a command-line program to sync files and directories to and from different cloud storage providers.|https://rclone.org/|github.com|Rclone
        Kopia|Kopia.KopiaUI|Cross-platform backup tool for Windows, macOS & Linux with fast, incremental backups, client-side end-to-end encryption, compression and…|https://github.com/kopia/kopia|github.com|Kopia Authors
        restic|restic.restic|Fast, secure, efficient backup program|https://github.com/restic/restic|github.com|restic
        #Security and privacy
        Bitwarden|Bitwarden.Bitwarden|A secure and free password manager for all of your devices.|https://bitwarden.com/|github.com|Bitwarden Inc.
        KeePassXC|KeePassXCTeam.KeePassXC|KeePassXC is a cross-platform community-driven port of the Windows application “Keepass Password Safe”.|https://keepassxc.org/|github.com|KeePassXC Team
        KeePass|DominikReichl.KeePass|KeePass, the free, open source, light-weight and easy-to-use password manager.|https://keepass.info/|sourceforge.net|Dominik Reichl
        1Password|AgileBits.1Password|Top-Rated Password Manager for Personal & Business Use.|https://1password.com/downloads/windows|c.1password.com|AgileBits Inc.
        Proton Pass|Proton.ProtonPass|Open-source and encrypted password manager.|https://proton.me/pass|proton.me|Proton AG
        Malwarebytes|Malwarebytes.Malwarebytes|Cyber Security Software and Anti-Malware.|https://www.malwarebytes.com/mwb-download|data-cdn.mbamupdates.com|Malwarebytes
        VeraCrypt|IDRIX.VeraCrypt|VeraCrypt is a free open source disk encryption software for Windows, Mac OSX and Linux.|https://veracrypt.io/|github.com|IDRIX
        Proton VPN|Proton.ProtonVPN|High-speed Swiss VPN that safeguards your privacy.|https://protonvpn.com/|vpn.protondownload.com|Proton AG
        NordVPN|NordSecurity.NordVPN|A VPN for Windows will improve your security while you’re connected to the internet on your PC.|https://nordvpn.com/|downloads.nordcdn.com|Nord Security
        Mullvad VPN|MullvadVPN.MullvadVPN|Mullvad is an open-source commercial virtual private network service based in Sweden.|https://mullvad.net/|github.com|Mullvad VPN
        OpenVPN Connect|OpenVPNTechnologies.OpenVPNConnect|Securely access your organization's network resources.|https://openvpn.net/client/|packages.openvpn.net|OpenVPN Inc.
        WireGuard|WireGuard.WireGuard|Fast, Modern, Secure VPN Tunnel.|https://www.wireguard.com/install/|download.wireguard.com|WireGuard LLC
        Cloudflare WARP|Cloudflare.Warp|1.1.1.1 with WARP replaces the connection between your device and the Internet with a modern, optimized, protocol.|https://one.one.one.one/|downloads.cloudflareclient.com|Cloudflare, Inc.
        Tailscale|Tailscale.Tailscale|Tailscale is a WireGuard based mesh VPN, used to connect your computers and other devices together securely without proxies.|https://tailscale.com/download|pkgs.tailscale.com|Tailscale Inc.
        ZeroTier|ZeroTier.ZeroTierOne|A Smart Ethernet Switch for Earth.|https://www.zerotier.com/download|download.zerotier.com|ZeroTier, Inc.
        simplewall|Henry++.simplewall|Simple tool to configure Windows Filtering Platform (WFP) which can configure network activity on your computer.|https://github.com/henrypp/simplewall/releases/tag/v.3.8.7|github.com|Henry++
        Portmaster|Safing.Portmaster|Portmaster is a free and open-source application that puts you back in charge over all your computers network connections.|https://safing.io/|updates.safing.io|Safing ICS Technologies GmbH
        Proton Authenticator|Proton.ProtonAuthenticator|Secure two-factor authentication app by Proton|https://proton.me/authenticator|proton.me|Proton AG
        Ente Auth|ente-io.auth-desktop|Open source 2FA authenticator, with end-to-end encrypted backups.|https://github.com/ente-io/ente|github.com|ente.io
        NordPass|NordSecurity.NordPass|Securely Store, Manage & Autofill Passwords|https://nordpass.com/|downloads.npass.app|NordPass Team
        Dashlane|Dashlane.Dashlane|Dashlane fills all your passwords, payments, and personal details wherever you need them, across the web, on any device.|https://www.dashlane.com|d3qm0vl2sdkrc.cloudfront.net|Dashlane, Inc.
        Keeper|KeeperSecurity.KeeperDesktop|The top-rated password manager for protecting you, your family and your business from password-related data breaches and cyberthreats.|https://www.keepersecurity.com/download.html|download.keepersecurity.com|Keeper Security Inc
        Buttercup|Buttercup.Buttercup|A free, open-source and cross-platform password manager.|https://buttercup.pw/|github.com|MadDev
        Yubico Authenticator|Yubico.Authenticator|Authenticator to generate 2-step verification codes using your YubiKey|https://www.yubico.com/products/yubico-authenticator/|github.com|Yubico AB
        Gpg4win|GnuPG.Gpg4win|A secure solution for file and email encryption.|https://www.gpg4win.org/|files.gpg4win.org|The Gpg4win Project
        Picocrypt|Picocrypt.Picocrypt|A very small, very simple, yet very secure encryption tool.|https://github.com/HACKERALERT/Picocrypt|github.com|Evan Su
        Surfshark|Surfshark.Surfshark|Surf the web without tracking with a VPN, shield your devices with Antivirus, & guard your identity with an all-in-one app.|https://surfshark.com/|downloads2.surfshark.com|Surfshark
        ExpressVPN|ExpressVPN.ExpressVPN|High-Speed, Secure & Anonymous VPN Service.|https://www.expressvpn.com/|www.expressvpn.works|Expressco Services, LLC
        Windscribe|Windscribe.Windscribe|Windscribe encrypts your browsing activity, blocks ads, and unblocks entertainment content|https://windscribe.com/|github.com|Windscribe Limited
        Private Internet Access|PrivateInternetAccess.PrivateInternetAccess|Hide the IP address & location|https://www.privateinternetaccess.com/|installers.privateinternetaccess.com|Private Internet Access, Inc.
        OpenVPN|OpenVPNTechnologies.OpenVPN|Create secure VPN connections over the internet with this VPN software.|https://openvpn.net/community/|swupdate.openvpn.org|OpenVPN, Inc.
        NetBird|Netbird.Netbird|Connect your devices into a secure WireGuard®-based overlay network with SSO, MFA and granular access controls.|https://netbird.io/|github.com|NetBird GmbH
        Twingate|Twingate.Client|Keep private resources and internet traffic protected with Zero Trust security tools built for the modern world of work.|https://www.twingate.com/download|binaries.twingate.com|Twingate Inc.
        v2rayN|2dust.v2rayN|A window to manage Xray and sing-box connections.|https://github.com/2dust/v2rayN|github.com|2dust
        Hiddify|Hiddify.Next|A multi-platform proxy app. Auto, SSH, VLESS, Vmess, Trojan, Reality, Sing-Box, Clash, Xray, Shadowsocks|https://github.com/hiddify/hiddify-next|github.com|Hiddify
        Bitdefender|Bitdefender.Bitdefender|Bitdefender Antivirus Free Edition is a free antivirus software especially designed to protect your Windows PC.|https://www.bitdefender.com/solutions/free.html|download.bitdefender.com|Bitdefender
        ClamAV|Cisco.ClamAV|ClamAV® is an open-source antivirus engine for detecting trojans, viruses, malware & other malicious threats.|https://github.com/Cisco-Talos/clamav|github.com|Cisco Systems, Inc.
        #Remote and network
        AnyDesk|AnyDesk.AnyDesk|AnyDesk is a German proprietary remote desktop tool distributed by AnyDesk Software GmbH.|https://anydesk.com/|download.anydesk.com|AnyDesk Software GmbH
        TeamViewer|TeamViewer.TeamViewer|Secure remote access and support.|https://www.teamviewer.com/en/download/windows/|download.teamviewer.com|TeamViewer
        PuTTY|PuTTY.PuTTY|A free implementation of SSH and Telnet for Windows and Unix platforms, along with an xterm terminal emulator.|https://www.chiark.greenend.org.uk/~sgtatham/putty/|the.earth.li|Simon Tatham
        WinSCP|WinSCP.WinSCP|Free SFTP, SCP, S3 and FTP client for Windows.|https://winscp.net/|sourceforge.net|Martin Prikryl
        Cyberduck|Iterate.Cyberduck|A libre server and cloud storage browser for Mac and Windows with support for FTP, SFTP, WebDAV, Amazon S3, OpenStack Swift…|https://cyberduck.io/|update.cyberduck.io|iterate GmbH
        MobaXterm|Mobatek.MobaXterm|Enhanced terminal for Windows with X11 server, tabbed SSH client, network tools and much more.|https://mobaxterm.mobatek.net/|download.mobatek.net|Mobatek
        Termius|Termius.Termius|Modern SSH client for Windows.|https://termius.com/free-ssh-client-for-windows|autoupdate.termius.com|Termius Corporation
        mRemoteNG|mRemoteNG.mRemoteNG|An open source, multi-protocol, tabbed remote connections manager allowing you to view all of your connections in a simple yet…|https://mremoteng.org/download|github.com|Next Generation Software
        Wireshark|WiresharkFoundation.Wireshark|The world's most popular network protocol analyzer.|https://www.wireshark.org/|2.na.dl.wireshark.org|The Wireshark developer community
        Nmap|Insecure.Nmap|Nmap ('Network Mapper') is a free and open source utility for network discovery and security auditing.|https://nmap.org|nmap.org|Nmap Project
        Advanced IP Scanner|Famatech.AdvancedIPScanner|Advanced IP Scanner shows all network devices, gives you access to shared folders, and can even remotely switch computers off.|https://www.advanced-ip-scanner.com/|download.advanced-ip-scanner.com|Famatech
        Chrome Remote Desktop|Google.ChromeRemoteDesktopHost|The easy way to remotely connect with your home or work computer, or share your screen with others.|https://remotedesktop.google.com/|dl.google.com|Google LLC
        TightVNC|GlavSoft.TightVNC|Free, Lightweight, Fast and Reliable Remote Control / Remote Desktop Software|https://www.tightvnc.com/|www.tightvnc.com|GlavSoft LLC.
        TigerVNC|TigerVNC.TigerVNC|High performance, multi-platform VNC client and server|https://tigervnc.org/|sourceforge.net|TigerVNC project
        UltraVNC|uvncbvba.UltraVNC|VNC client and server graphical desktop sharing via RFB protocol|https://uvnc.com/downloads/ultravnc.html|uvnc.eu|uvnc bvba
        Remote Desktop Manager|Devolutions.RemoteDesktopManager|Remote Connections & Passwords. Everywhere!|https://remotedesktopmanager.com/|cdn.devolutions.net|Devolutions inc.
        Splashtop|Splashtop.SplashtopBusiness|Splashtop Business - Secure Remote Access and Support|https://www.splashtop.com/|download.splashtop.com|Splashtop Inc.
        Tabby|Eugeny.Tabby|A terminal for a more modern age.|https://tabby.sh/|github.com|Tabby Developers
        Warp|Warp.Warp|Warp is the intelligent terminal with AI and your dev team’s knowledge built-in.|https://www.warp.dev/windows-terminal|app.warp.dev|Denver Technologies, Inc.
        WezTerm|wez.wezterm|A GPU-accelerated cross-platform terminal emulator and multiplexer implemented in Rust.|https://wezterm.org|github.com|Wez Furlong
        Alacritty|Alacritty.Alacritty|Alacritty is a free and open-source GPU accelerated terminal emulator focused on performance and simplicity.|https://github.com/alacritty/alacritty|github.com|Alacritty
        Hyper|Vercel.Hyper|A terminal built on web technologies|https://hyper.is/|github.com|ZEIT, Inc.
        Angry IP Scanner|angryziber.AngryIPScanner|Angry IP scanner is a very fast IP address and port scanner.|https://angryip.org/|github.com|Angry IP Scanner
        Fing|Fing.Fing|A complete network monitoring solution for home and small offices that catalogs and secures your devices in one click.|https://www.fing.com/desktop/|get.fing.com|Fing Ltd
        Speedtest|Ookla.Speedtest.Desktop|The definitive way to test the speed and performance of your internet connection.|https://www.speedtest.net/apps/windows|install.speedtest.net|Ookla
        curl|cURL.cURL|Command line tool and library for transferring data with URLs|https://curl.se/|curl.se|curl
        Wget|JernejSimoncic.Wget|Wget is a command line utility for retrieving files using HTTP, HTTPS, FTP and FTPS.|https://eternallybored.org/misc/wget/|eternallybored.org|Jernej Simoncic
        #Downloads
        Free Download Manager|SoftDeluxe.FreeDownloadManager|Free Download Manager (FDM for short) is a free, efficient, and comprehensive solution for managing all your downloads.|https://www.freedownloadmanager.org/download.htm|files2.freedownloadmanager.org|Softdeluxe
        JDownloader|AppWork.JDownloader|Download Manager for File Hosters.|https://jdownloader.org|installer.jdownloader.org|AppWork GmbH
        Motrix|agalwood.Motrix|A full-featured download manager that supports downloading HTTP, FTP, BitTorrent, Magnet, and more.|https://motrix.app|github.com|AGALWOOD
        Transmission|Transmission.Transmission|Transmission is a cross-platform BitTorrent client.|https://transmissionbt.com/|github.com|Transmission Project
        Deluge|DelugeTeam.Deluge|Deluge is a lightweight, Free Software, cross-platform BitTorrent client.|https://deluge-torrent.org|download.deluge-torrent.org|Deluge Team
        BiglyBT|BiglySoftware.BiglyBT|A feature filled, open source, ad-free, bittorrent client.|https://www.biglybt.com/|github.com|Bigly Software
        PicoTorrent|PicoTorrent.PicoTorrent|PicoTorrent is designed to be a friendly BitTorrent client for Windows with high performance and low memory usage.|https://picotorrent.org/|github.com|PicoTorrent contributors.
        Internet Download Manager|Tonec.InternetDownloadManager|Internet Download Manager (IDM) is a tool to increase download speeds by up to 5 times, resume and schedule downloads.|https://www.internetdownloadmanager.com/|download.internetdownloadmanager.com|Tonec Inc.
        Xtreme Download Manager|subhra74.XtremeDownloadManager|Download accelerator and video downloader.|https://github.com/subhra74/xdm|github.com|Subhra Das Gupta
        AB Download Manager|amir1376.ABDownloadManager|A Download Manager that speeds up your downloads.|https://abdownloadmanager.com/|github.com|abdownloadmanager.com
        Gopeed|monkeyWie.Gopeed|Open source, lightweight, native, supports (HTTP, BitTorrent, Magnet , etc.) for downloading.|https://gopeed.com/|github.com|monkeyWie
        SABnzbd|SABnzbdTeam.SABnzbd|SABnzbd is an Open Source Binary Newsreader written in Python.|https://sabnzbd.org/|github.com|The SABnzbd Team
        Nicotine+|Nicotine+.Nicotine+|Graphical client for the Soulseek peer-to-peer network|https://nicotine-plus.org/|github.com|Nicotine+ Team
        Jackett|Jackett.Jackett|API Support for your favorite torrent trackers.|https://github.com/Jackett/Jackett|github.com|Jackett
        yt-dlp GUI|jely2002.youtube-dl-gui|A cross-platform GUI for yt-dlp (youtube-dl) made in Tauri and Vue 3|https://github.com/jely2002/youtube-dl-gui|github.com|Jelle Glebbeek
        #Hardware and tuning
        CPU-Z|CPUID.CPU-Z|Shows details about your processor, memory and motherboard.|https://www.cpuid.com/softwares/cpu-z.html|download.cpuid.com|CPUID, Inc.
        GPU-Z|TechPowerUp.GPU-Z|GPU-Z is a lightweight system utility designed to provide vital information about your video card and graphics processor.|https://www.techpowerup.com/gpuz/|us1-dl.techpowerup.com|TechPowerUp
        HWiNFO|REALiX.HWiNFO|Comprehensive Hardware Analysis, Monitoring and Reporting for Windows and DOS.|https://www.hwinfo.com/download/|www.sac.sk|Martin Malik, REALiX s.r.o.
        HWMonitor|CPUID.HWMonitor|Voltages, temperatures and fans speed monitoring.|https://www.cpuid.com/softwares/hwmonitor.html|download.cpuid.com|CPUID, Inc.
        CrystalDiskInfo|CrystalDewWorld.CrystalDiskInfo|A HDD/SSD utility software which supports parts of USB, Intel RAID and NVMe.|https://crystalmark.info/en/software/crystaldiskinfo/|sourceforge.net|Crystal Dew World
        CrystalDiskMark|CrystalDewWorld.CrystalDiskMark|A simple disk benchmark software.|https://crystalmark.info/en/software/crystaldiskmark/|sourceforge.net|Crystal Dew World
        MSI Afterburner|Guru3D.Afterburner|Graphics card monitoring and overclocking.|https://www.msi.com/Landing/afterburner|ftp.nluug.nl|MSI Co., LTD
        RivaTuner Statistics Server|Guru3D.RTSS|Framerate monitoring, On-Screen Display and high-performance video capture service provider for other graphics card utilities.|https://www.guru3d.com/download/rtss-rivatuner-statistics-server-download/|ftp.nluug.nl|Unwinder
        FanControl|Rem0o.FanControl|A highly focused fan controlling software for Windows.|https://getfancontrol.com/|github.com|Remi Mercier Software Inc
        OpenRGB|OpenRGB.OpenRGB|Open source RGB lighting control that doesn't depend on manufacturer software.|https://openrgb.org/|github.com|OpenRGB
        SignalRGB|WhirlwindFX.SignalRgb|SignalRGB lets you control and sync your favorite RGB devices with one free application.|https://www.signalrgb.com/|release.signalrgb.com|WhirlwindFX
        Logitech G HUB|Logitech.GHUB|Logitech G HUB Software lets you customize Logitech G gaming devices.|https://support.logi.com/hc/en-us/articles/360025298133|download01.logi.com|Logitech, Inc.
        Logi Options+|Logitech.OptionsPlus|Customization App for Logitech Devices.|https://www.logitech.com/software/logi-options-plus|download01.logi.com|Logitech
        Corsair iCUE 5|Corsair.iCUE.5|iCUE unites all of your compatible CORSAIR components and devices, making your PC greater than the sum of its parts.|https://www.corsair.com/|www3.corsair.com|Corsair
        SteelSeries GG|SteelSeries.GG|SteelSeries GG helps create better connections with your gear, your people and your game.|https://steelseries.com/gg|engine.steelseriescdn.com|SteelSeries ApS
        Razer Synapse|RazerInc.RazerInstaller.Synapse4|Cloud-based configurator and manager for Razer devices.|https://www.razer.com/synapse-4|dl.razerzone.com|Razer Inc.
        NZXT CAM|NZXT.CAM|Fast, efficient, and easy-to-use, allowing you to control every aspect of your computer.|https://www.nzxt.com/camapp|nzxt-app.nzxt.com|NZXT, Inc.
        Cinebench|Maxon.CinebenchR23|Cinebench is a tool to compare CPU and graphics performance across various systems and platforms.|https://www.maxon.net/en/cinebench|installer.maxon.net|Maxon
        OCCT|OCBase.OCCT.Personal|OCCT is the most popular all-in-one stability check & stress test tool available.|https://www.ocbase.com/occt-personal-use|www.ocbase.com|OCCT
        FurMark|Geeks3D.FurMark.2|GPU Stress Test, OpenGL and Vulkan Graphics Benchmark.|https://geeks3d.com/furmark/downloads/|gpumagick.com|Geeks3D
        Intel Driver Support Assistant|Intel.IntelDriverAndSupportAssistant|The Intel® Driver & Support Assistant enables you to scan computing devices for the latest drivers available from Intel.|https://www.intel.com/content/www/us/en/support/detect.html|dsadata.intel.com|Intel
        Snappy Driver Installer Origin|GlennDelahoy.SnappyDriverInstallerOrigin|Install missing drivers and update old drivers.|https://www.glenn.delahoy.com/snappy-driver-installer-origin/|www.glenn.delahoy.com|Glenn Delahoy
        Speccy|Piriform.Speccy|Fast, lightweight, advanced system information at your fingertips.|https://www.ccleaner.com/speccy|download.ccleaner.com|Piriform
        CPU-Z ROG Edition|CPUID.CPU-Z.ROG|CPU-Z Customized for Asus ROG|https://www.cpuid.com/softwares/cpu-z.html|download.cpuid.com|CPUID, Inc.
        CapFrameX|CXWorld.CapFrameX|Frametime capture and analysis tool|https://github.com/CXWorld/CapFrameX|github.com|DevTechProfile
        Libre Hardware Monitor|LibreHardwareMonitor.LibreHardwareMonitor|A free software fork of Open Hardware Monitor that can monitor the temperature sensors, fan speeds, voltages, load and clock speeds of your…|https://github.com/LibreHardwareMonitor/LibreHardwareMonitor|github.com|LibreHardwareMonitor
        Lenovo Legion Toolkit|BartoszCichecki.LenovoLegionToolkit|Lightweight replacement of Lenovo Vantage for Lenovo Legion laptops.|https://github.com/BartoszCichecki/LenovoLegionToolkit|github.com|Bartosz Cichecki
        Lenovo System Update|Lenovo.SystemUpdate|Enable IT administrators to distribute updates for software, drivers, and BIOS in a managed environment from a local server.|https://support.lenovo.com/|download.lenovo.com|Lenovo
        Wacom|Wacom.WacomTabletDriver|Wacom Tablet Driver Software|https://www.wacom.com/support/product-support/drivers|cdn.wacom.com|Wacom Technology Corp.
        #Development
        Visual Studio Code|Microsoft.VisualStudioCode|Microsoft Visual Studio Code is a code editor redefined and optimized for building and debugging modern web and cloud applications.|https://code.visualstudio.com/|vscode.download.prss.microsoft.com|Microsoft Corporation
        VSCodium|VSCodium.VSCodium|VSCodium is a community-driven, freely-licensed and telemetry-free rebuilt of Microsoft's Visual Studio Code.|https://vscodium.com/|github.com|VSCodium
        Visual Studio Community|Microsoft.VisualStudio.2022.Community|Everything you need to build modern apps - free for you, built for impact.|https://visualstudio.microsoft.com/|download.microsoft.com|Microsoft Corporation
        Cursor|Anysphere.Cursor|The AI Code Editor.|https://www.cursor.com/|downloads.cursor.com|Anysphere
        Zed|ZedIndustries.Zed|High-performance, multiplayer code editor from the creators of Atom and Tree-sitter.|https://zed.dev/windows|github.com|Zed Industries
        Sublime Text|SublimeHQ.SublimeText.4|Sublime is a sophisticated cross-platform text editor for code, markup and prose.|https://www.sublimetext.com/|download.sublimetext.com|Sublime HQ Pty Ltd
        JetBrains Toolbox|JetBrains.Toolbox|Manage your IDEs the easy way.|https://www.jetbrains.com/toolbox-app/|download.jetbrains.com|JetBrains
        IntelliJ IDEA Community|JetBrains.IntelliJIDEA.Community|The Leading Java and Kotlin IDE.|https://www.jetbrains.com/idea|download.jetbrains.com|JetBrains s.r.o.
        PyCharm Community|JetBrains.PyCharm.Community|The Python IDE for Professional Developers.|https://www.jetbrains.com/pycharm/|download.jetbrains.com|JetBrains s.r.o.
        Android Studio|Google.AndroidStudio|The official Integrated Development Environment (IDE) for Android app development.|https://developer.android.com/studio|edgedl.me.gvt1.com|Google LLC
        Git|Git.Git|A free and open source distributed version control system.|https://gitforwindows.org/|github.com|The Git Development Community
        GitHub Desktop|GitHub.GitHubDesktop|Focus on what matters instead of fighting with Git.|https://github.com/apps/desktop|desktop.githubusercontent.com|GitHub, Inc.
        GitHub CLI|GitHub.cli|Take GitHub to the command line.|https://cli.github.com/|github.com|GitHub, Inc.
        Python 3.13|Python.Python.3.13|Python is a programming language that lets you work more quickly and integrate your systems more effectively.|https://www.python.org/|www.python.org|Python Software Foundation
        Node.js LTS|OpenJS.NodeJS.LTS|Run JavaScript Everywhere.|https://nodejs.org/|nodejs.org|Node.js Foundation
        .NET SDK 10|Microsoft.DotNet.SDK.10|Tools to build apps with .NET 10.|https://dotnet.microsoft.com|download.microsoft.com|Microsoft Corporation
        Java 21 (Temurin)|EclipseAdoptium.Temurin.21.JDK|Eclipse Temurin JDK is the open source Java SE build based upon OpenJDK.|https://adoptium.net/|github.com|Eclipse Adoptium
        Go|GoLang.Go|An open source programming language that makes it simple to build secure, scalable systems.|https://go.dev/|go.dev|https://go.dev
        Rust (rustup)|Rustlang.Rustup|The Rust toolchain installer.|https://rust-lang.github.io/rustup/|static.rust-lang.org|The Rust Programming Language
        PowerShell 7|Microsoft.PowerShell|PowerShell is a cross-platform task automation solution made up of a command-line shell, a scripting language, and a…|https://microsoft.com/PowerShell|download.microsoft.com|Microsoft Corporation
        Docker Desktop|Docker.DockerDesktop|An application for the building and sharing of containerized applications.|https://www.docker.com/products/docker-desktop|desktop.docker.com|Docker Inc.
        Podman Desktop|RedHat.Podman-Desktop|Manage different container engines from a single UI and tray icon.|https://github.com/containers/podman-desktop|github.com|RedHat
        Postman|Postman.Postman|The Collaboration Platform for API Development.|https://www.postman.com/downloads/|dl.pstmn.io|Postman
        Insomnia|Insomnia.Insomnia|The Desktop API client for REST and GraphQL. Make requests, inspect responses.|https://insomnia.rest/|github.com|Kong
        Bruno|Bruno.Bruno|Opensource IDE For Exploring and Testing API's (lightweight alternative to Postman/Insomnia).|https://www.usebruno.com/|github.com|Anoop M D
        DBeaver|DBeaver.DBeaver.Community|Free Universal Database Tool.|https://dbeaver.io/download/|github.com|DBeaver Corp
        HeidiSQL|HeidiSQL.HeidiSQL|A lightweight client for managing MariaDB, MySQL, SQL Server, PostgreSQL and SQLite, written in Delphi.|https://www.heidisql.com/|github.com|Ansgar Becker
        CMake|Kitware.CMake|CMake is a cross-platform, open-source build system generator.|https://cmake.org/|github.com|Kitware
        Neovim|Neovim.Neovim|Vim-fork focused on extensibility and usability.|https://neovim.io/|github.com|neovim.io
        WinMerge|WinMerge.WinMerge|WinMerge is an open source differencing and merging tool for Windows.|https://winmerge.org/|github.com|Thingamahoochie Software
        HxD|MHNexus.HxD|Hex and Disk Editor.|https://mh-nexus.de/en/hxd/|mh-nexus.de|Maël Hörz
        VirtualBox|Oracle.VirtualBox|VirtualBox is a general-purpose full virtualization software for x86_64 hardware (with version 7.1 additionally for…|https://www.virtualbox.org/|download.virtualbox.org|Oracle and/or its affiliates
        Unity Hub|Unity.UnityHub|Manage multiple installations of the Unity Editor, create new projects, and access your work.|https://unity.com/unity-hub|public-cdn.cloud.unity3d.com|Unity Technologies Inc.
        Godot|GodotEngine.GodotEngine|Multi-platform 2D and 3D game engine.|https://godotengine.org/download/windows|github.com|Godot Engine
        Arduino IDE|ArduinoSA.IDE.stable|Open-source electronic prototyping platform enabling users to create interactive electronic objects.|https://www.arduino.cc/en/software|github.com|Arduino SA
        Inno Setup|JRSoftware.InnoSetup|Inno Setup is an open-source installation builder for Windows applications.|https://jrsoftware.org/isinfo.php|github.com|jrsoftware.org
        Visual Studio Build Tools|Microsoft.VisualStudio.2022.BuildTools|These Build Tools allow you to build Visual Studio projects from a command-line interface.|https://visualstudio.microsoft.com/|download.microsoft.com|Microsoft Corporation
        Visual Studio 2026 Community|Microsoft.VisualStudio.Community|Everything you need to build modern apps - free for you, built for impact.|https://visualstudio.microsoft.com/|download.microsoft.com|Microsoft Corporation
        WebStorm|JetBrains.WebStorm|The smartest JavaScript IDE|https://www.jetbrains.com/webstorm/|download.jetbrains.com|JetBrains s.r.o.
        Rider|JetBrains.Rider|Fast & powerful cross-platform .NET IDE|https://www.jetbrains.com/rider/|download.jetbrains.com|JetBrains s.r.o.
        CLion|JetBrains.CLion|A cross-platform IDE for C and C++|https://www.jetbrains.com/clion/|download.jetbrains.com|JetBrains s.r.o.
        GoLand|JetBrains.GoLand|The complete IDE crafted for Gophers|https://www.jetbrains.com/go/|download.jetbrains.com|JetBrains s.r.o.
        PhpStorm|JetBrains.PhpStorm|Lightning-smart PHP IDE|https://www.jetbrains.com/phpstorm/|download.jetbrains.com|JetBrains s.r.o.
        DataGrip|JetBrains.DataGrip|The Cross-Platform IDE for Databases & SQL by JetBrains|https://www.jetbrains.com/datagrip/|download.jetbrains.com|JetBrains s.r.o.
        RubyMine|JetBrains.RubyMine|Empowering Ruby Developers|https://www.jetbrains.com/ruby/|download.jetbrains.com|JetBrains s.r.o.
        NetBeans|Apache.NetBeans|Development Environment, Tooling Platform and Application Framework.|https://netbeans.apache.org/|archive.apache.org|Apache NetBeans
        Code::Blocks|CodeBlocks.CodeBlocks|The IDE with all the features you need, having a consistent look, feel and operation across platforms.|https://www.codeblocks.org/|sourceforge.net|The Code::Blocks Team
        Dev-C++|Embarcadero.Dev-C++|A fast, portable, simple, and free C/C++ IDE|https://www.embarcadero.com/free-tools/dev-cpp|github.com|Embarcadero Technologies Inc.
        CodeLite|CodeLite.CodeLite|CodeLite is an open source, free, cross platform IDE specialized in C, C++, PHP and JavaScript (mainly for backend developers using…|https://codelite.org/|downloads.codelite.org|Eran Ifrah
        Antigravity|Google.Antigravity|Experience liftoff with the next-gen agent platform.|https://antigravity.google/|storage.googleapis.com|Google
        Trae|ByteDance.Trae|An adaptive AI IDE that transforms how you work, collaborating with you to run faster.|https://www.trae.ai/|lf-cdn.trae.ai|SPRING (SG) PTE. LTD
        Claude Code|Anthropic.ClaudeCode|Unleash Claude’s raw power directly in your terminal. Search million-line codebases instantly.|https://claude.com/claude-code|downloads.claude.ai|Anthropic PBC
        Codex|OpenAI.Codex|Codex CLI is an open‑source local coding agent that runs in your terminal, letting you write, edit, and understand code without leaving the…|https://github.com/openai/codex|github.com|OpenAI, Inc.
        GitHub Copilot CLI|GitHub.Copilot|GitHub Copilot CLI brings the power of Copilot coding agent directly to your terminal.|https://github.com/github/copilot-cli|github.com|GitHub, Inc.
        Pulsar|Pulsar-Edit.Pulsar|A Community-led Hyper-Hackable Text Editor|https://github.com/pulsar-edit/pulsar|github.com|Pulsar Edit
        Geany|Geany.Geany|A powerful, stable and lightweight programmer's text editor that provides tons of useful features without bogging down your workflow.|https://www.geany.org|github.com|The Geany developer team
        Kate|KDE.Kate|Advanced Text Editor|https://kate-editor.org/|cdn.kde.org|KDE e.V.
        Vim|vim.vim|Vim is a highly configurable text editor built to make creating and changing any kind of text very efficient|https://www.vim.org/|github.com|Bram Moolenaar et al.
        Helix|Helix.Helix|Helix Editor|https://helix-editor.com/|github.com|Helix
        GNU Emacs|GNU.Emacs|An extensible, customizable, free/libre text editor - and more.|https://www.gnu.org/software/emacs/|ftp.gnu.org|GNU Project
        Lapce|Lapce.Lapce|Lightning-fast and Powerful Code Editor written in Rust|https://lapce.dev|github.com|Lapce
        BlueJ|BlueJTeam.BlueJ|A free Java Development Environment designed for beginners, used by millions worldwide.|https://www.bluej.org/|github.com|BlueJ Team
        Thonny|AivarAnnamaa.Thonny|Thonny is a Python IDE meant for learning programming.|https://thonny.org/|github.com|Aivar Annamaa
        Anaconda|Anaconda.Anaconda3|Python/R distribution for data science and machine learning.|https://www.anaconda.com/download|repo.anaconda.com|Anaconda, Inc.
        uv|astral-sh.uv|An extremely fast Python package and project manager, written in Rust.|https://github.com/astral-sh/uv|github.com|Astral Software Inc.
        Python 3.12|Python.Python.3.12|Python is a programming language that lets you work more quickly and integrate your systems more effectively.|https://www.python.org/|www.python.org|Python Software Foundation
        RStudio|Posit.RStudio|RStudio is an integrated development environment (IDE) for R.|https://posit.co/products/open-source/rstudio/|download1.rstudio.org|Posit Software
        Julia|Julialang.Julia|Julia is a high-level, high-performance, dynamic programming language.|https://julialang.org/downloads/|julialang-s3.julialang.org|Julia Language
        Ruby|RubyInstallerTeam.Ruby.3.4|The Ruby language execution environment|https://rubyinstaller.org/downloads/|github.com|RubyInstaller Team
        PHP|PHP.PHP.8.4|PHP 8.4|https://php.net/|downloads.php.net|PHP Group
        Lua|DEVCOM.Lua|Lua is a powerful, efficient, lightweight, embeddable scripting language. LuaRocks is the package manager for Lua modules.|https://github.com/DevelopersCommunity/cmake-lua|github.com|DEVCOM
        Zig|zig.zig|General-purpose programming language and toolchain for maintaining robust, optimal, and reusable software.|https://ziglang.org/|ziglang.org|Zig Programming Language
        LLVM|LLVM.LLVM|A collection of modular and reusable compiler and toolchain technologies.|https://llvm.org/|github.com|LLVM
        MSYS2|MSYS2.MSYS2|Software Distribution and Building Platform for Windows|https://github.com/msys2/msys2-installer|github.com|The MSYS2 Developers
        Deno|DenoLand.Deno|A modern runtime for JavaScript and TypeScript|https://deno.com/|github.com|Deno Land Inc.
        Bun|Oven-sh.Bun|Incredibly fast JavaScript runtime, bundler, test runner, and package manager – all in one|https://bun.sh/|github.com|Oven-sh
        Node.js|OpenJS.NodeJS|Run JavaScript Everywhere|https://nodejs.org/|nodejs.org|Node.js Foundation
        NVM|CoreyButler.NVMforWindows|A node.js version management utility for Windows. Ironically written in Go.|https://github.com/coreybutler/nvm-windows|github.com|Ecor Ventures LLC
        Yarn|Yarn.Yarn|Yarn is a package manager that doubles down as project manager.|https://yarnpkg.com/|github.com|Yarn Contributors
        pnpm|pnpm.pnpm|Fast, disk space efficient package manager.|https://pnpm.io/|github.com|pnpm
        Microsoft OpenJDK|Microsoft.OpenJDK.21|The Microsoft Build of OpenJDK is a new no-cost long-term supported distribution and Microsoft's new way to collaborate and contribute to…|https://www.microsoft.com/openjdk|aka.ms|Microsoft
        Sourcetree|Atlassian.Sourcetree|Sourcetree simplifies how you interact with your Git repositories so you can focus on coding.|https://www.sourcetreeapp.com/|product-downloads.atlassian.com|Atlassian
        GitKraken|Axosoft.GitKraken|The legendary Git client with an ultra-intuitive GUI, a powerful terminal, and offers a seamless experience for Windows, Mac and Linux.|https://www.gitkraken.com/git-client|api.gitkraken.dev|GitKraken
        Fork|Fork.Fork|A fast and friendly git client for Mac and Windows.|https://fork.dev/|cdn.fork.dev|Fork
        Sublime Merge|SublimeHQ.SublimeMerge|Git GUI client from the makers of Sublime Text|https://www.sublimemerge.com/|download.sublimetext.com|Sublime HQ Pty Ltd
        TortoiseGit|TortoiseGit.TortoiseGit|Windows Shell Interface to Git|https://tortoisegit.org/|download.tortoisegit.org|TortoiseGit
        TortoiseSVN|TortoiseSVN.TortoiseSVN|TortoiseSVN is a really easy to use Revision control/version control/source control software for Windows.|https://tortoisesvn.net/downloads.html|sourceforge.net|TortoiseSVN
        Git LFS|GitHub.GitLFS|Git Large File Storage is a command line extension and specification for managing large files with Git.|https://github.com/git-lfs|github.com|GitHub, Inc.
        Lazygit|JesseDuffield.lazygit|Simple terminal UI for git commands.|https://github.com/jesseduffield/lazygit|github.com|Jesse Duffield
        Oh My Posh|JanDeDobbeleer.OhMyPosh|Prompt theme engine for any shell|https://ohmyposh.dev/|github.com|Jan De Dobbeleer
        Starship|Starship.Starship|The minimal, blazing-fast, and infinitely customizable prompt for any shell!|https://starship.rs/|github.com|Starship Contributors
        ImHex|WerWolv.ImHex|A Hex Editor for Reverse Engineers, Programmers and people who value their retinas when working at 3 AM.|https://github.com/WerWolv/ImHex|github.com|WerWolv
        dnSpyEx|dnSpyEx.dnSpy|dnSpyEx is a unofficial continuation of the dnSpy project which is a debugger and .NET assembly editor.|https://github.com/dnSpyEx/dnSpy|github.com|dnSpyEx
        ILSpy|icsharpcode.ILSpy|Cross-Platform .NET assembly browser and decompiler.|https://github.com/icsharpcode/ILSpy|github.com|ICSharpCode Team
        NSIS|NSIS.NSIS|A professional open source system to create Windows installers|https://nsis.sourceforge.io/Download|sourceforge.net|Nullsoft and Contributors
        WiX|WiXToolset.WiXToolset|WiX Toolset build tools include everything you need to create installations on your development and build machines.|https://github.com/wixtoolset/wix3|github.com|.NET Foundation
        MongoDB Compass|MongoDB.Compass.Full|The GUI for MongoDB. Visually explore your data.|https://www.mongodb.com/products/compass|github.com|MongoDB Inc
        MySQL Workbench|Oracle.MySQLWorkbench|Integrated tools environment for database design, modeling, development, administration, and migration.|https://www.mysql.com/products/workbench/|cdn.mysql.com|Oracle Corporation
        PostgreSQL|PostgreSQL.PostgreSQL.17|The World's Most Advanced Open Source Relational Database|https://www.postgresql.org/download/windows/|get.enterprisedb.com|PostgreSQL Global Development Group
        pgAdmin|PostgreSQL.pgAdmin|Open Source administration and development platform for PostgreSQL|https://www.pgadmin.org/download/pgadmin-4-windows/|ftp.postgresql.org|The pgAdmin Development Team
        MariaDB|MariaDB.Server|The innovative open source database|https://mariadb.org/download/|downloads.mariadb.org|MariaDB Corporation Ab
        DB Browser for SQLite|DBBrowserForSQLite.DBBrowserForSQLite|A high quality, visual, open source tool to create, design, and edit database files compatible with SQLite.|https://sqlitebrowser.org/dl/|github.com|DB Browser for SQLite Team
        Beekeeper Studio|beekeeper-studio.beekeeper-studio|A modern, easy to use, and good looking SQL client for MySQL, Postgres, SQLite, SQL Server, and more. Oh, it's also open source :-).|https://www.beekeeperstudio.io/|github.com|Beekeeper Studio Team
        Another Redis|qishibo.AnotherRedisDesktopManager|A faster, better and more stable redis desktop manager.|https://github.com/qishibo/AnotherRedisDesktopManager|github.com|Another
        XAMPP|ApacheFriends.Xampp.8.2|A completely free, easy to install Apache distribution containing MariaDB, PHP, and Perl.|https://www.apachefriends.org/download.html|sourceforge.net|Apache Friends
        Laragon|LeNgocKhoa.Laragon|Laragon - fast & powerful local development environment|https://laragon.org/|github.com|leokhoa
        Rancher Desktop|SUSE.RancherDesktop|Kubernetes and container management to the desktop.|https://rancherdesktop.io/|github.com|SUSE
        Minikube|Kubernetes.minikube|minikube quickly sets up a local Kubernetes cluster on macOS, Linux, and Windows.|https://minikube.sigs.k8s.io/docs|github.com|Kubernetes
        kubectl|Kubernetes.kubectl|A command line tool for communicating with a Kubernetes cluster's control plane, using the Kubernetes API|https://kubernetes.io/docs/reference/kubectl/|dl.k8s.io|The Kubernetes Authors
        Helm|Helm.Helm|The Package Manager for Kubernetes|https://helm.sh/|get.helm.sh|Helm
        Lens|Mirantis.Lens|The Kubernetes IDE|https://k8slens.dev/download|downloads.k8slens.dev|Mirantis, Inc.
        Terraform|Hashicorp.Terraform|A tool for building, changing, and versioning infrastructure safely and efficiently.|https://github.com/hashicorp/terraform|releases.hashicorp.com|HashiCorp
        Vagrant|Hashicorp.Vagrant|Build and manage virtual machine environments in a single workflow|https://developer.hashicorp.com/vagrant|releases.hashicorp.com|HashiCorp
        AWS CLI|Amazon.AWSCLI|Universal Command Line Interface for Amazon Web Services|https://aws.amazon.com/cli/|awscli.amazonaws.com|Amazon Web Services
        QEMU|SoftwareFreedomConservancy.QEMU|A generic and open source machine emulator and virtualizer.|https://qemu.weilnetz.de/|qemu.weilnetz.de|QEMU Community
        Hoppscotch|hoppscotch.Hoppscotch|Open Source API Development Ecosystem|https://github.com/hoppscotch/releases|github.com|hoppscotch
        Yaak|Yaak.app|The most intuitive desktop API client. Organize and execute REST, GraphQL, WebSockets, Server Sent Events, and gRPC.|https://github.com/mountain-loop/yaak|github.com|Mountain Loop Labs
        Unity 6|Unity.Unity.6000|The world’s leading platform for real-time content creation|https://unity.com/download|download.unity3d.com|Unity Technologies ApS
        DevToys|DevToys-app.DevToys|DevToys is a Swiss Army knife for developers.|https://devtoys.app/|github.com|DevToys
        Fastfetch|Fastfetch-cli.Fastfetch|Like neofetch, but much faster because written mostly in C.|https://github.com/fastfetch-cli/fastfetch|github.com|fastfetch-cli
        #AI
        Claude|Anthropic.Claude|Anthropic's assistant as a desktop app.|https://claude.ai/download|downloads.claude.ai|Anthropic, PBC
        ChatGPT|OpenAI.ChatGPT|OpenAI's assistant as a desktop app.|https://chatgpt.com/download|persistent.oaistatic.com|OpenAI
        Ollama|Ollama.Ollama|Get up and running with large language models locally.|https://ollama.com/|github.com|Ollama
        LM Studio|ElementLabs.LMStudio|Discover, download, and run local LLMs.|https://lmstudio.ai/|installers.lmstudio.ai|LM Studio
        Jan|Jan.Jan|Turn your computer into an AI computer.|https://jan.ai/|github.com|Jan
        Cherry Studio|kangfenmao.CherryStudio|A desktop client that supports for multiple LLM providers|https://cherry-ai.com/|github.com|support@cherry-ai.com
        GPT4All|nomic.gpt4all|GPT4All is a GUI application for loading and interacting with Generative AI models|https://github.com/nomic-ai/gpt4all|github.com|Nomic
        Pinokio|pinokiocomputer.pinokio|AI Browser|https://github.com/pinokiocomputer/pinokio|github.com|https://twitter.com/cocktailpeanut
        ComfyUI|Comfy.ComfyUI-Desktop|A desktop app for ComfyUI, the most powerful and modular diffusion model GUI, api and backend with a graph/nodes interface|https://github.com/Comfy-Org/desktop|download.todesktop.com|Comfy Org
        LobeChat|LobeHub.LobeHub|An open-source, modern-design AI chat framework. Supports Multi AI Providers (OpenAI / Claude 4 / Gemini / Ollama / DeepSeek / Qwen)…|https://github.com/lobehub/lobe-chat|github.com|LobeHub
        Open WebUI|OpenWebUI.OpenWebUI|Your AI, right on your desktop. Open WebUI as a native app. Run models locally or connect to any server. No Docker, no terminal, no setup.|https://openwebui.com/|github.com|Open WebUI Inc.
        Microsoft Copilot|Microsoft.Copilot|Microsoft Copilot is an AI companion for work and everyday life.|https://copilot.microsoft.com/|download.microsoft.com|Microsoft Corporation
        Buzz|ChidiWilliams.Buzz|Buzz transcribes and translates audio offline on your personal computer. Powered by OpenAI's Whisper.|https://github.com/chidiwilliams/buzz|sourceforge.net|Chidi Williams
        #Runtimes
        Visual C++ 2015+ x64|Microsoft.VCRedist.2015+.x64|Libraries needed by many apps and games (64-bit).|https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist|download.visualstudio.microsoft.com|Microsoft Corporation
        Visual C++ 2015+ x86|Microsoft.VCRedist.2015+.x86|Libraries needed by many apps and games (32-bit).|https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist|download.visualstudio.microsoft.com|Microsoft Corporation
        .NET Desktop Runtime 8|Microsoft.DotNet.DesktopRuntime.8|Needed to run desktop apps made with .NET 8.|https://dotnet.microsoft.com|download.microsoft.com|Microsoft Corporation
        .NET Desktop Runtime 10|Microsoft.DotNet.DesktopRuntime.10|Needed to run desktop apps made with .NET 10.|https://dotnet.microsoft.com|download.microsoft.com|Microsoft Corporation
        DirectX|Microsoft.DirectX|Older DirectX libraries that some games still need.|https://www.microsoft.com/en-gb/download/details.aspx|download.microsoft.com|Microsoft Corporation
        WebView2 Runtime|Microsoft.EdgeWebView2Runtime|Embed web content (HTML, CSS, and JavaScript) in your native applications with Microsoft Edge WebView2.|https://developer.microsoft.com/microsoft-edge/webview2/|msedge.sf.dl.delivery.mp.microsoft.com|Microsoft Corporation
        Java 8 Runtime|Oracle.JavaRuntimeEnvironment|The Java runtime, needed by programs and games written in Java.|https://www.oracle.com/|javadl.oracle.com|Oracle Corporation
        XNA Framework|Microsoft.XNARedist|Libraries needed by games made with XNA.|https://www.microsoft.com/en-gb/download/details.aspx|download.microsoft.com|Microsoft Corporation
        OpenAL|CreativeTechnology.OpenAL|OpenAL is a cross-platform 3D audio API appropriate for use with gaming applications and many other types of audio applications.|https://openal.org/|openal.org|Creative Technology Ltd.
        .NET Desktop Runtime 6|Microsoft.DotNet.DesktopRuntime.6|.NET is a free, cross-platform, open-source developer platform for building many different types of applications.|https://dotnet.microsoft.com/en-us/download/dotnet/6.0|builds.dotnet.microsoft.com|Microsoft Corporation
        .NET Desktop Runtime 9|Microsoft.DotNet.DesktopRuntime.9|.NET is a free, cross-platform, open-source developer platform for building many different types of applications.|https://dotnet.microsoft.com|download.microsoft.com|Microsoft Corporation
        ASP.NET Core Runtime 8|Microsoft.DotNet.AspNetCore.8|.NET is a free, cross-platform, open-source developer platform for building many different types of applications.|https://dotnet.microsoft.com|download.microsoft.com|Microsoft Corporation
        .NET Framework|Microsoft.DotNet.Framework.DeveloperPack_4|A technology that supports building and running Windows apps and web services.|https://dotnet.microsoft.com/download/dotnet-framework|download.microsoft.com|Microsoft Corporation
        WinFsp|WinFsp.WinFsp|Windows File System Proxy - FUSE for Windows|https://winfsp.dev/|github.com|Navimatics LLC
        Dokan|dokan-dev.Dokany|User mode file system library for windows with FUSE Wrapper|https://dokan-dev.github.io/|github.com|Dokany Project
        HidHide|Nefarius.HidHide|Gaming input peripherals device firewall for Windows.|https://github.com/nefarius/HidHide|github.com|Nefarius Software Solutions e.U.
        """;

    public static IEnumerable<CatalogApp> All()
    {
        var category = "";
        foreach (var line in Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line[0] == '#')
            {
                category = line.Substring(1);
                continue;
            }
            var part = line.Split('|');
            yield return new CatalogApp(category, part[0], part[1], part[2], part[3], part[4], part[5]);
        }
    }
}
