# EasyBIS

Dalamud plugin that loads gear sheets exported from xivgear.app (JSON) and shows what is still missing.

- `/easybis` opens the window. The buttons at the top import from the clipboard or from one or more files. Options are in the Settings tab.
- Checks equipped gear, armoury chest and inventory live. Saddlebag and retainers are remembered from the last time they were open.
- Highlights the slots in the game's Character window: green is done, yellow needs melds, blue is owned but not equipped, red is missing. Hover a slot for details.
- Frames items of the set in the inventory and armoury chest: blue is ready to equip, yellow needs melds. Tabs that hold one are framed too.
- Frames gear and materia in the materia melding window: what still needs melds, what is done, and which materia goes in next.
- Shows the stats of the finished set like xivgear does, with food, race and party bonus from the sheet.
- Lists missing gear, missing or wrong melds, materia and food in stock.
- For sheets with item level sync, items with the same synced stats count as well.
- The chosen stats of relic weapons are shown, but not verified.

## Install

1. In game, open `/xlsettings` -> Experimental -> Custom Plugin Repositories.
2. Paste `https://raw.githubusercontent.com/Spvvd/EasyBIS/main/repo.json`, click `+` and save.
3. Open `/xlplugins`, search for "EasyBIS" and install it. Open it with `/easybis`.

This is a third-party repository, not part of the official Dalamud plugin list. After a game patch the plugin may not load until a new version is released.

## Build

    dotnet build EasyBIS -c Release
    dotnet test EasyBIS.Tests

The plugin is `EasyBIS/bin/Release/EasyBIS.dll`. The tests read the installed game; set `FFXIV_SQPACK` if its `sqpack` folder is elsewhere. To run only the tests that do not need the game, add `--filter "Category!=Game"`.

## Release

Push a tag with a four-number version:

    git tag v0.1.0.0
    git push origin v0.1.0.0

The Release workflow builds and tests that version, publishes it as a GitHub release and updates `repo.json`, so users get the update in `/xlplugins`.
