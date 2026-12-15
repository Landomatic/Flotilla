# Flotilla

Flotilla manages UBOAT mods, load order, saved profiles, and shared setups. This Windows release continues the work started by [Harry149](https://github.com/Harry149/Flotilla) and includes changes by [Landomatic](https://github.com/Landomatic). The source builds on Harry's commit `5063b95`.

## Download and run

Get the Windows x64 Easy-Start ZIP from [Releases](https://github.com/Landomatic/Flotilla/releases). Close the previous instance, extract the ZIP into a new folder, and run `Flotilla.exe`. The ZIP includes English and Turkish start guides. The app is self-contained.

The 1.99.0 upgrade preview uses the original Flotilla data folder. On first run it copies compatible profiles, settings and backups from Import Test. Original settings win when both copies have a preference. Close all older copies before starting the preview. The app shares the game's active mod setup and Steam subscriptions with earlier builds.

## Changes since 0.1.11

- **Installed** loads only rows near the visible part of the list. Search refreshes after a short pause. Use the × to clear the Installed query and resume its filters.
- **Load order** can be changed by dragging the dots or clicking a position number, typing a new number, and pressing Enter. Filtered lists use positions from the full order.
- **Saved profiles** have a **View Profile** preview and a **Filter by these mods** action. The preview shows saved order and missing entries. The filter narrows Installed without switching profiles. The Filters menu shows the active profile and can clear that filter on its own.
- **Workshop removal** asks before unsubscribing. Steam handles the Workshop files. **View on the Workshop** opens the item page.
- **Version warnings** use the base UBOAT version when UBOAT Expanded changes the log's version label. Dependency warnings still apply.

Browse and Installed both have a clear search button. The Tour covers the current menus. Creator credits refresh uploader-only cache entries sooner and still rely on the official Steam creator panel.

**Settings > Check now** checks the stable releases in this repository. Enable background checks in Settings if you want them. Drafts and prereleases stay out of that update feed. The original executable still needs a one-time replacement or a bridge release from Harry149's repository.

## Build and test

Use Windows and the .NET 10 SDK.

```powershell
dotnet publish src/Flotilla/Flotilla.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

Run each console test project in `tests` with `dotnet run --project <project-path> -c Release`. Steam removal tests use simulated responses and temporary files.

The [0.1.11 author changelog](Flotilla-0.1.11-Author-Changelog.txt) and [test notes](Flotilla-ImportTest-0.1.11-Test-Notes.txt) document the earlier review build.

## Writing release notes for the update popup

Write the full GitHub release notes as usual. At the very end of the release body, add a hidden comment with a short plain-text summary for each language you want to include. Use Flotilla's language codes, include an `en` summary, and keep each summary at 420 characters or fewer. Put the comment after the first 420 characters, including line breaks, for compatibility with older Flotilla builds that show a raw excerpt.

```text
<!-- flotilla-popup
{
  "en": "Flotilla now shows a short summary in the update popup.",
  "de": "Flotilla zeigt jetzt eine kurze Zusammenfassung im Updatefenster."
}
-->
```

## Attribution and license

Harry149 created the original Flotilla. Landomatic's original contributions in this distribution are licensed under [CC BY-NC 4.0](LICENSE-CC-BY-NC-4.0.txt). Upstream code, assets, and third-party components retain their respective terms. Earlier grants remain in effect for the copies distributed under them.
