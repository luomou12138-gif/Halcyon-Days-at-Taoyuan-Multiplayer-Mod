# Taoyuan Together 0.7.3.2 beta

Fixes a loading stall when Steam restores a linked character whose FarmToolRack0 entry lacks companion data. Close the game and back up your co-op data and single-player saves first. Update in the original launcher folder. Keep TYCoopRuntime and the custom location file. Click Play Together to update the Steam chest guard. Accept the first-time prompt if needed. Exit fully at the title screen, load the same character from Steam, and save normally once. The guard restores missing rack data in memory. It does not issue new tools or downgrade saves made by a newer game.


Hotfix for a host crash on guest sickle hits. In build 25930170 Crop and Flower share a native drop routine. The plugin observes the spawn event once and avoids patching either alias. Keep both host and guests up to date.

This package contains the source of the unofficial co-op launcher, co-op plugin, Steam chest guard and optional private relay for Halcyon Days at Taoyuan on Windows x64. It supports Steam build 25930170, protocol 18. Read Guide.html and Disclaimer.html before playing.

AI wrote the launcher. The author and friends tested the mod and made repeated revisions. With limited time available for manual play, they also used AI-assisted host and guest tests. Automated checks cover individual results. They cannot guarantee compatibility or protect every save. Report problems to luomou12138@Gmail.com after removing account details, codes and private paths.

Players leaving mid-mine return to their farm on reload. Leaving the session ends loans and bars re-entry for that run.

Protocol 18 adds individual market listings, a separate shovel permission and the host’s three native skip preferences. It also supports guided mine parties, shared combat, per-fighter loot and temporary equipment views. Farm work can continue while the host is away. The host validates the requested plots using the farm map, with no farm objects spawned in the current mine. The update also preserves the native tool rack and bucket water levels when syncing guest roles.

Each player can post up to three barter listings. Sellers set per-buyer caps. The market supports manual collection and private trade notices. The yard chest uses the installed game’s wooden chest sprites and palette. No game textures are distributed. G works beside the chest. F5 is restricted to the three farmhouse interiors.

## Build from this source

Start the matching friend package once with your own licensed Steam game. Close it after the F2 prompt appears. Its separate TYCoopRuntime folder contains the generated BepInEx interop assemblies. Do not redistribute game files, generated interfaces, the runtime folder or private data.

Use Windows PowerShell, .NET Framework 4.8 and .NET SDK 6 or 8. The release was tested with SDK 6.0.410. Adjust the paths, then run these commands from the extracted source folder.

```powershell
$runtime = 'D:\Coop\TYCoopRuntime'
$launcher = 'D:\Coop\TaoyuanTogether.exe'
.\Build.ps1 -Runtime $runtime -Launcher $launcher -OutDir .\release-zh -SkipRelay
.\Build.ps1 -Runtime $runtime -Launcher $launcher -OutDir .\release-en -SkipRelay -English
```

The build uses the fixed dependency archives in tools if present. Supplying -Launcher lets it extract and check both dependencies from the existing package. Only -Download enables downloads. Use -PluginOnly for the DLL alone. The launcher restores the embedded plugin when preparing the runtime.

## Language and saves

Both launchers embed the same plugin. The child process receives TY_TOGETHER_UI=en or zh. The setting is local to that process. Native game content retains the game's own language. Per-player chat, emote tokens, save identifiers and the network protocol do not depend on that setting. Built-in status lines use LocalText. Keep network field bounds and stable save identifiers when adding translations.

Multiplayer verification needs a separate licensed account for each player. Test with independent copies and isolated saves. Close the game and back up the original jtnxrzlm folder and all of TaoyuanTogether_Data before using a modified build. Never merge a guest character into an arbitrary save based on its name.

## Optional components

Co-op runs separately. The default first-run prompt offers a dedicated Steam chest guard. After consent, the launcher adds winhttp.dll, doorstop_config.ini and the TaoyuanChestGuard folder. Compatible builds automatically load the guard when you press Play. Existing files are checked for conflicts. Remove it under Chest guard with the game closed. See launcher/GuardInstall.cs, guard/ChestGuard.cs and src/ChestIdentity.cs. A six-digit number alone cannot identify a private chest.

The optional mode switch under drop is only for a separate dedicated layout, with its own version marker and expected checksums. Normal launcher users do not need it.

Steam and an existing LAN do not require a relay. Developers with .NET SDK 8 can use .\Build.ps1 -RelayOnly. Keep relay access credentials with the host. Guests receive the per-room code only. See the relay directory for details and THIRD-PARTY.txt for dependencies.
