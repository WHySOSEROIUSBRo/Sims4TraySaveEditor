# The Sims 4 Tray Save Editor

[한국어 README](README.md) · [Download Beta 0.9](release/Sims4TraySaveEditor-Beta-0.9.zip?raw=true)

**Version** Beta 0.9 (v26) · **Creator** 당근빠따랄 · **Written** December 17, 2026

> I made this so you lot can build your starter maps more easily. Made with AI. I’ll update it if I’ve got tokens left.
>
> Fork it, hack it, share it however you want. I don’t mind. I’m all for it.

A Windows editor for building a Sims 4 starter save with households from your Tray while the game is closed. Pick who lives where, tweak Sims and households, then write a separate save slot you can open in the game.

![World map and editing toolbar](screenshots/01-world-map.png)

## Getting started

1. Extract the [Beta 0.9 ZIP](release/Sims4TraySaveEditor-Beta-0.9.zip?raw=true) and run `exe/Sims4TraySaveEditor-Beta-0.9.exe`.
2. Open a base save. The editor reads `saves` and `Tray` under `Electronic Arts/The Sims 4` in your Windows Documents folder.
3. Pick a lot and a household on the map, then queue your move-in and other edits. Check the placement queue before saving.
4. Save to an unused slot. The editor creates a `Slot_XXXXXXXX.save` that you can open under **Load Game** in The Sims 4.

The public build starts without any pre-registered Tray households. It reads your local Tray, and you can fill **My Library** with the households you add in the editor.

## Features in Beta 0.9

| Screen | What you can do |
| --- | --- |
| World map | Switch worlds, hover to see lot outlines, and click for the lot name, type, dimensions, base land value, and occupants. A verified household photo appears when available. |
| Move in and evict | Place a Tray household, one from My Library, or an unhoused household from the save on a vacant residential lot or on one with an eviction queued. Quick town editing draws from eligible households in My Library. |
| Library and households | `Tray` shows households you haven’t added to the editor’s library yet, `My Library` shows the ones you’ve added, and `ALL` shows both. Use portrait previews to browse, copy an individual Sim from another Tray household, remove a member from the target roster, or edit household funds. |
| Sims and skills | Edit names, set one surname for the household, add, remove, or change supported skill levels and traits, and edit eligible life stages, days elapsed, occult forms, needs, and a temporary mood. |
| Relationships and genealogy | Choose Sims from households on other lots and in other worlds. Edit friendship, romance, and supported directional sentiments. In the DNA tree, change the focus Sim and use the position of a `+` to connect relatives. Selected special relationships are also supported. |
| Starting household | Use the plumbob on a lot card to choose the one household the slot starts with. Picking another clears the previous choice. Clicking the active plumbob again clears the starting household. |
| Review and recovery | Export the placement queue to CSV, undo or redo supported edits, and recover a draft checkpoint saved at 30-second intervals. The CC/DLC audit exports to TXT. The interface supports Korean and English. |

## Screenshots

| Move-in options for a vacant lot | DNA family tree | Sim and skill editor |
| --- | --- | --- |
| ![Vacant residential lot with move-in options](screenshots/02-vacant-lot.png) | ![Genealogy tree with portraits and family links](screenshots/03-family-tree.png) | ![Panels for skill levels, traits, and Sim state](screenshots/04-sim-editor.png) |

## Supported scope

- Save writing supports **The Sims 4 save build `1.129.39.1030`**. **New Save** uses an existing save as its base. The editor keeps the original and writes your edits to a new slot.
- Move-ins target verified, ordinary residential lots. Tray import checks the roster and appearance data. Some special states, species, occult forms, and references must pass additional checks. The editor preserves original fields outside the scope of an edit, including unedited mod traits.
- The CC/DLC audit compares references with files you have installed. CC still needs to be installed for the game to display it. The lot-building edit button is in development.

## Source and data flow

`source/` contains the C# WinForms application and its build-time map, icon, and font resources.

```mermaid
flowchart TD
    Save["Base Slot_XXXXXXXX.save"] --> Catalog["SaveCatalog → SaveSnapshot"]
    Tray["Tray household files and portraits"] --> Library["TrayLibrary / TrayImport → TrayFamily"]
    Map["Map registrations and installed DLC/CC references"] --> UI["PlannerForm and editing panels"]
    Catalog --> UI
    Library --> UI
    UI --> Draft["Placement / EditorSaveChange"]
    Draft --> Preview["Map preview, queue, and recovery draft"]
    Save --> Write["EditorSaveWriter / SlotCopy"]
    Draft --> Write
    Write --> NewSave["Verified new Slot_XXXXXXXX.save"]
```

| Code | Input and output |
| --- | --- |
| [Program.cs](source/Program.cs), [SaveCatalog.cs](source/SaveCatalog.cs) | `Program` locates the Documents profile and starts the editor. `SaveCatalog.Load` reads the DBPF container into a `SaveSnapshot` with worlds, lots, households, Sims, and the base file’s fingerprint. |
| [TrayLibrary.cs](source/TrayLibrary.cs), [TrayImport.cs](source/TrayImport.cs) | Produce `TrayFamily` records and portrait paths from `.householdbinary` and its companion files. Check roster and appearance references before placement or a single-member copy. |
| [PhotoCatalog.cs](source/PhotoCatalog.cs), [MapCanvas.cs](source/MapCanvas.cs), [FamilyDependencyAudit.cs](source/FamilyDependencyAudit.cs) | Map image coordinates to save lot IDs for clickable areas. Read installed files to report on CC and DLC references. |
| [PlannerForm.cs](source/PlannerForm.cs), [PlannerTrayMemberWorkspace.cs](source/PlannerTrayMemberWorkspace.cs), [RelationshipWorkspace.cs](source/RelationshipWorkspace.cs), [GenealogyWorkspace.cs](source/GenealogyWorkspace.cs), [SimSkillsWorkspace.cs](source/SimSkillsWorkspace.cs) | Turn selected lots, Sims, and edited values into `Placement` and `EditorSaveChange` records. Existing Sims use save IDs, and Sims pending import use a Tray filename plus the Sim ID in that file. |
| [EditorSaveWriter.cs](source/EditorSaveWriter.cs), [EditorSaveWriterWire.cs](source/EditorSaveWriterWire.cs), [SlotCopy.cs](source/SlotCopy.cs) | Validate the base fingerprint and edit records, allocate new Sim and household IDs where needed, and resolve their references. Preserve protobuf fields outside the edit, verify a temporary output, then move it to the new slot. |
| [PlannerDraftHistory.cs](source/PlannerDraftHistory.cs), [DraftRecoveryStore.cs](source/DraftRecoveryStore.cs) | Keep the edit history and recovery checkpoints. Require a matching base save when restoring a draft. |

### Build from source

You’ll need 64-bit Windows, the .NET Framework compiler, and Node.js. Run this in PowerShell from the repository root.

```powershell
& .\source\Build-Editor.ps1 -OutputPath .\Sims4TraySaveEditor-Beta-0.9.exe
```

See the [map data](source/MapPhotoMapping.json) for map image sources and the [LINE Seed KR license](source/fonts/LINESeedKR-OFL.txt) for font terms. The creator’s permission to fork, modify, and share applies to the project code.
