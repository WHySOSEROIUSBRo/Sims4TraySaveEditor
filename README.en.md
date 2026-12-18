# The Sims 4 Tray Save Editor

[한국어 README](README.md) · [Download Beta 0.92](https://github.com/WHySOSEROIUSBRo/Sims4TraySaveEditor/raw/refs/heads/main/release/Sims4TraySaveEditor-Beta-0.92.zip) · [Starting save](starting-save/Slot_0000002b.save?raw=true)

**Version** Beta 0.92 · **Creator** 당근빠따랄 · **Written** December 17, 2026 · **Updated** December 19, 2026

> I made this so you lot can build your starter maps more easily. Made with AI. I’ll update it if I’ve got tokens left.
>
> Fork it, hack it, share it however you want. I don’t mind. I’m all for it.

A Windows editor for building a Sims 4 starter save with households from your Tray while the game is closed. Pick who lives where, tweak Sims and households, then write a separate save slot you can open in the game.

![World map and editing toolbar](screenshots/01-world-map.png)

## Getting started

1. Extract the [Beta 0.92 ZIP](https://github.com/WHySOSEROIUSBRo/Sims4TraySaveEditor/raw/refs/heads/main/release/Sims4TraySaveEditor-Beta-0.92.zip) and run `exe/Sims4TraySaveEditor-Beta-0.92.exe`.
2. Open a base save. The editor reads `saves` and `Tray` under `Electronic Arts/The Sims 4` in your Windows Documents folder. You can also use the included starting save.
3. Pick a lot and a household on the map, then queue your move-in and other edits. Check the placement queue before saving.
4. Save to an unused slot. The editor creates a `Slot_XXXXXXXX.save` that you can open under **Load Game** in The Sims 4.

## Starting save

**Filename** [`Slot_0000002b.save`](starting-save/Slot_0000002b.save?raw=true)

The ZIP includes the starting save in `starting-save/`. EA account metadata has been anonymized in this public copy. With the game closed, copy the file with its original filename to `Documents/Electronic Arts/The Sims 4/saves` and open the slot in the game's **Load Game** menu. If a file with that name is already there, back it up first. You can also open it as a base save in the editor. The households, Sim appearances and lots may vary depending on the DLC and CC installed on your PC. In-game loading of the public copy has yet to be tested.

## What's new in Beta 0.92

- **Tray move-ins** fix cases such as the Charm household, where Tray Sims have verified engagement or dating links. When the Tray file has no relationship scores, initial points use values observed in ordinary game saves.
- **Residential lot checks** handle eligible apartments and penthouses in worlds such as San Myshuno, and ordinary residential lots in worlds such as Britechester, after checking ownership and unit identities.
- **Trait selection** has an expanded catalogue of verified traits from installed content. Existing mod traits outside the selected edits remain in the save.
- **Career editing** has its own map toolbar button and panel. Pick supported jobs, tracks and ranks, or remove a job. Adding a skill also keeps the Sim and skill editor open.
- **School editing** supports elementary and high school grades F, D, C, B and A. Eligible teens can drop out and re-enroll, with the school record and dropout trait updated together.
- **Occult settings** can convert ordinary human Sims aged teen or older to aliens, vampires, mermaids, spellcasters, werewolves, fairies or ghosts. Ineligible options explain missing DLC, age or appearance constraints. Ghosts support verified death causes including fire, hunger, drowning and old age. Existing saved forms are preserved, and the game generates new transformation forms when a converted Sim loads.

### What's new in Beta 0.91

- **Tray import** handles the Bailey–Moon household's localized names. Eligible cats and dogs can move in with their families.
- **Changing a Sim to a teen** updates the life stage and days elapsed, and enrolls the Sim in high school if eligible. The editor retains compatible jobs and preserves career history when it can safely end an adult career. It explains why a change is blocked if the Sim is pregnant, has an active career session, or has another incompatible state.
- **DNA family tree** uses the `+` on either side of the focus Sim to add siblings. You can add a sibling with unknown parents, choose one or two shared parents, set up a step-sibling, or add an adoptive child or sibling.
- **Household photos** stay available after you save and reopen a slot. The editor stores verified portraits and their Tray links in its local data folder. Once a portrait is cached, you can still view it on that PC if you move the original Tray files. For slots written by older versions, the editor shows a photo when it can match the Sim to an existing Tray entry.

## Features

| Screen | What you can do |
| --- | --- |
| World map | Switch worlds, hover to see lot outlines, and click for the lot name, type, dimensions, base land value, and occupants. A verified household photo appears when available. |
| Move in and evict | Place a Tray household, one from My Library, or an unhoused household from the save on a vacant residential lot or on one with an eviction queued. Quick town editing draws from eligible households in My Library. |
| Library and households | `Tray` shows households you haven’t added to the editor’s library yet, `My Library` shows the ones you’ve added, and `ALL` shows both. Use portrait previews to browse, copy an individual Sim from another Tray household, remove a member from the target roster, or edit household funds. |
| Sims and skills | Edit names, set one surname for the household, add, remove, or change supported skill levels and traits, and edit eligible life stages, days elapsed, occult forms, needs, and a temporary mood. |
| Careers and school | Choose or remove supported career tracks and ranks, set school grades from F to A, and update supported high school dropout or re-enrollment status and its associated trait. |
| Relationships and genealogy | Choose Sims from households on other lots and in other worlds. Edit friendship, romance, and supported directional sentiments. In the DNA tree, change the focus Sim and use the position of a `+` to connect relatives. Selected special relationships are also supported. |
| Starting household | Use the plumbob on a lot card to choose the one household the slot starts with. Picking another clears the previous choice. Clicking the active plumbob again clears the starting household. |
| Review and recovery | Export the placement queue to CSV, undo or redo supported edits, and recover a draft checkpoint saved at 30-second intervals. The CC/DLC audit exports to TXT. The interface supports Korean and English. |

## Screenshots

| Move-in options for a vacant lot | DNA family tree | Sim and skill editor |
| --- | --- | --- |
| ![Vacant residential lot with move-in options](screenshots/02-vacant-lot.png) | ![Genealogy tree with portraits and family links](screenshots/03-family-tree.png) | ![Panels for skill levels, traits, and Sim state](screenshots/04-sim-editor.png) |

## Supported scope

- Save writing supports **The Sims 4 save build `1.129.39.1030`**. Open an existing save and write your edits to a separate slot.
- **New Save** needs a compatible default-world template to start with the game's default households. Provide your own template to use this function. This release includes `Slot_0000002b.save` as a starting save. You can open that slot or your own existing save in the editor.
- The changes were checked by writing and rereading save copies. Gameplay testing of the new features in The Sims 4 client is still pending.
- Move-ins target verified residential lots and eligible apartment units. Tray import checks the roster and appearance data. Some special states, species, occult forms, and references must pass additional checks. New occult conversions target ordinary human Sims aged teen or older. Switching existing occult species and resurrecting ghosts are currently unsupported. The editor preserves original fields outside the scope of an edit, including unedited mod traits.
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
    Write --> Portraits["Saved household and Sim IDs linked to Tray portraits"]
    Portraits --> UI
```

| Code | Input and output |
| --- | --- |
| [Program.cs](source/Program.cs), [SaveCatalog.cs](source/SaveCatalog.cs) | `Program` locates the Documents profile and starts the editor. `SaveCatalog.Load` reads the DBPF container into a `SaveSnapshot` with worlds, lots, households, Sims, and the base file’s fingerprint. |
| [TrayLibrary.cs](source/TrayLibrary.cs), [TrayImport.cs](source/TrayImport.cs) | Produce `TrayFamily` records and portrait paths from `.householdbinary` and its companion files. Check roster and appearance references before placement or a single-member copy. |
| [PhotoCatalog.cs](source/PhotoCatalog.cs), [MapCanvas.cs](source/MapCanvas.cs), [FamilyDependencyAudit.cs](source/FamilyDependencyAudit.cs) | Map image coordinates to save lot IDs for clickable areas. Read installed files to report on CC and DLC references. |
| [PlannerForm.cs](source/PlannerForm.cs), [PlannerTrayMemberWorkspace.cs](source/PlannerTrayMemberWorkspace.cs), [RelationshipWorkspace.cs](source/RelationshipWorkspace.cs), [GenealogyWorkspace.cs](source/GenealogyWorkspace.cs), [SimSkillsWorkspace.cs](source/SimSkillsWorkspace.cs) | Turn selected lots, Sims, and edited values into `Placement` and `EditorSaveChange` records. Existing Sims use save IDs, and Sims pending import use a Tray filename plus the Sim ID in that file. |
| [EditorSaveWriter.cs](source/EditorSaveWriter.cs), [EditorSaveWriterWire.cs](source/EditorSaveWriterWire.cs), [SlotCopy.cs](source/SlotCopy.cs) | Validate the base fingerprint and edit records, allocate new Sim and household IDs where needed, and resolve their references. Preserve protobuf fields outside the edit, verify a temporary output, then move it to the new slot. |
| [CareerCatalog.cs](source/CareerCatalog.cs), [EditorSaveWriterCareers.cs](source/EditorSaveWriterCareers.cs), [EditorSaveWriterSchoolGrade.cs](source/EditorSaveWriterSchoolGrade.cs), [EditorSaveWriterOccult.cs](source/EditorSaveWriterOccult.cs) | Map verified career, rank, grade, and occult options to installed game data. Write changes to career and school state or occult transitions and verify the saved values when reading them back. |
| [PlannerPortraits.cs](source/PlannerPortraits.cs), [SavedTrayLinks.cs](source/SavedTrayLinks.cs), [ResidentPortraitStore.cs](source/ResidentPortraitStore.cs) | Store the Tray source and verified portraits against the household and Sim IDs assigned when saving. The editor uses those links when you reopen the slot. |
| [PlannerDraftHistory.cs](source/PlannerDraftHistory.cs), [DraftRecoveryStore.cs](source/DraftRecoveryStore.cs) | Keep the edit history and recovery checkpoints. Require a matching base save when restoring a draft. |

### Build from source

You’ll need 64-bit Windows, the .NET Framework compiler, and Node.js. Run this in PowerShell from the repository root.

```powershell
& .\source\Build-Editor.ps1 -OutputPath .\Sims4TraySaveEditor-Beta-0.92.exe
```

See the [map data](source/MapPhotoMapping.json) for map image sources and the [LINE Seed KR license](source/fonts/LINESeedKR-OFL.txt) for font terms. The creator’s permission to fork, modify, and share applies to the project code.
