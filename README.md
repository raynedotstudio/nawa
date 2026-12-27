<div align="center">
    <img src="https://github.com/raynedotstudio/github-resources/blob/main/branding/rayne.studio/wordmark_nawa.png"
        title="nawa" alt="nawa" width="320" />
    <p>
        <b>Not another wallpaper app. Wallpapers from all over the web, right on your desktop!</b>
    </p>
    <a href="https://github.com/raynedotstudio/nawa/releases/latest">
        <picture>
            <source media="(prefers-color-scheme: light)" srcset="https://github.com/raynedotstudio/github-resources/blob/main/general/github_light.svg">
            <source media="(prefers-color-scheme: dark)" srcset="https://github.com/raynedotstudio/github-resources/blob/main/general/github_dark.svg">
            <img src="https://github.com/raynedotstudio/github-resources/blob/main/general/github_dark.svg" alt="Get it from GitHub" width="200"/>
        </picture>
    </a>
    <br/><br/>
    <p>Made by rayne.studio</p>
</div>

**nawa** finds you wallpapers from all over the web. Photos, art, space, whatever you're in the mood for. Find one you like and set it as your desktop, your lock screen or both in one click. Or just save it for later.

nawa is still really early, so features and user interface elements may change. But as always, give your feedback and report issues as you find them! Enjoy.

## Appearance & design

nawa is built with WinUI 3 and the Windows App SDK, so it feels right at home on Windows 11. It works on Windows 10 too. It follows your system theme (or you can choose light or dark yourself), and the viewer is full screen, so you can actually see what you're about to put on your desktop.

## Features

- Wallpapers from 10 sources, including Unsplash, WallpaperHub, Basic Apple Guy, Bing, Wallhaven, NASA and even the Cleveland Museum of Art.
- All sources in one place. Pick a topic like nature, space, cities or art and see what every source has.
- Topics for every source, and search for the ones that support it.
- A full screen viewer. Use the arrow keys to flick through, or turn on shuffle. You can see who made each photo, its license and size, with links back to the photographer.
- Set as your desktop, lock screen or both. Choose fill, fit, stretch, center, tile or span, just like in Windows Settings.
- Save photos at the default size or the original (up to 4K), as JPEG or PNG. They go to Pictures > nawa, or wherever you'd like.
- History! Find anything you've viewed, saved or set before. Don't want it? Turn it off or clear it in settings.
- Right click any photo to open it on the site it came from.
- Unsplash works without an account. If you have your own access key, you can add it in settings.*1

## Downloads

There isn't a release yet, sorry! For now you'll need to [build nawa from source](#building-from-source). Once it's out, it'll be on the [releases page](https://github.com/raynedotstudio/nawa/releases/latest).

You'll need Windows 10 2004 or later, on x64 or ARM64. There's no installer or certificate, just unzip it and open `nawa.exe`.

> [!NOTE]
> nawa is still early, so features are subject to change and bugs may occur.

### Building from source

#### Prerequisites

- [Visual Studio 2026](https://visualstudio.microsoft.com/vs/) with the WinUI application development workload, or just the [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Windows SDK 10.0.26100 or later
- Git for Windows

```sh
git clone https://github.com/raynedotstudio/nawa.git
```

#### Build the project

Open `Nawa.slnx` in Visual Studio and press <kbd>F5</kbd> to build and launch the app. If you'd rather use a terminal:

```sh
cd nawa
dotnet build
```

You don't need any API keys to build it. The Windows Community Toolkit Labs feed is already set up in `nuget.config`.

## Contributing

If you'd like to contribute, feel free to submit a pull request. Want to add a new source? Make a class in `Services` that inherits from `PhotoService`, then add it to `PhotoService.All`. That's it :)

You can also [submit an issue](https://github.com/raynedotstudio/nawa/issues/new) if you've found a bug or have an idea.

## Credits

nawa is designed and developed by [Joseph Beattie (@josephbeattie)](https://github.com/josephbeattie).

Wallpapers come from these places. A huge thank you to everyone who shares their work on them!

- [Unsplash](https://unsplash.com) and its photographers. If Unsplash can't be reached, we use the Unsplash photos on [Lorem Picsum](https://picsum.photos) instead. Using Unsplash without a key is based on [unsplash_api by tytydraco](https://github.com/tytydraco/unsplash_api).
- [WallpaperHub](https://www.wallpaperhub.app).
- [Basic Apple Guy](https://basicappleguy.com). Images are resized by [wsrv.nl](https://wsrv.nl).
- [Bing](https://www.bing.com) daily photos.
- [Wallhaven](https://wallhaven.cc).
- [Wikimedia Commons](https://commons.wikimedia.org).
- [NASA Image and Video Library](https://images.nasa.gov).
- [ESA/Hubble](https://esahubble.org), [ESA/Webb](https://esawebb.org) and [ESO](https://www.eso.org).
- [The Cleveland Museum of Art](https://www.clevelandart.org) and its [Open Access](https://openaccess-api.clevelandart.org) collection.

It also uses these projects:

- [Windows App SDK and WinUI 3](https://github.com/microsoft/WindowsAppSDK).
- [Windows Community Toolkit](https://github.com/CommunityToolkit/Windows) and [Windows Community Toolkit Labs](https://github.com/CommunityToolkit/Labs-Windows).
- [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons).

## Licensing

This is free software with no warranty of any kind. Sorry :(

Photos belong to the people who made them, and each one has its own license. You can see it in the viewer, so check it before using a photo for anything other than your wallpaper. Licenses for other software we use are in [THIRD-PARTY-NOTICES.txt](/THIRD-PARTY-NOTICES.txt).

nawa is not affiliated with any of the sources above.

## Notes

*1 - Without a key, nawa uses the same endpoints as the Unsplash website. With one, it uses the official [Unsplash API](https://unsplash.com/developers).
