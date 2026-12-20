# Space

Explore disk usage, find duplicates and compare folder scans.

## Build and run

Use Windows 10 (2004 or newer) or Windows 11, the .NET 8 SDK and PowerShell 7. Run `./build.ps1` from the repository root.

Open `Apps\Space\Space.exe`. Keep the files in its folder together. To add desktop and Start menu shortcuts run `./install.ps1`. Run `./install.ps1 -Remove` before moving the folder.

## Using Space

Pick a drive or folder, or scan the Downloads, temporary files or Jellyfin shortcut. The media shortcut defaults to `Z:\JELLYFIN` and can be changed. The map shows logical file sizes. Hard links can count more than once. Select tiles to explore folders, or inspect Largest files and 90+ days. The latter uses last modification dates. Duplicates hashes nonempty same-size candidates on demand. Large scans can be cancelled. Preview supports common images and text, with metadata for other files.

Space skips linked, offline, system and excluded entries. Exclusions and the last 200 scan summaries stay in the local Space library. Compare repeat scans of the same location under History. Drive health reflects Windows volume status where available. Recycle is an individual confirmed action for eligible files on fixed drives. Cancel if Windows offers permanent deletion.

## Testing

Run `./test.ps1` after building. Generated test files stay under Tests.

[All apps](https://github.com/Yung1sclan/Apps) · [HK Grotesk license](HKGrotesk-OFL.txt) · [Inter license](Inter-LICENSE.txt)
