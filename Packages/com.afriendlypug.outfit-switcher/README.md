# Outfit Switcher

Keeps a list of outfits on one VRChat avatar and uploads each one as its own avatar, with its own blueprint ID.

## Installing

Needs Unity 2022.3 and the VRChat Avatars SDK 3.10.7 or newer.

Copy the `com.afriendlypug.outfit-switcher` folder into your project's `Packages` folder.

If the project already has the loose scripts, delete `OutfitSwitcher.cs` and `Editor/OutfitSwitcherEditor.cs` from `Assets/Extras/Other/OutfitSwitcher` first, with Unity closed. Keep the `Thumbnails` folder. Switchers already in your scenes keep their outfits.

## Using it

1. Right-click your avatar in the Hierarchy and choose `Add Outfit Switcher`. This adds a child object tagged EditorOnly, so it is never uploaded.
2. Drag objects from the Hierarchy onto the box in the window to make an outfit, or onto an existing card to add to it.
3. Press `Select for upload` on an outfit, then build and upload from the VRChat SDK panel as usual.

`Tools > Outfit Switcher` reopens the window.

## Notes

- Objects that only belong to other outfits are tagged EditorOnly and switched off, so they are left out of the upload. An object listed in several outfits stays in whenever one of them is selected.
- An outfit with no blueprint ID uploads as a new avatar. The new ID is then remembered on that outfit.
- The eye button previews an outfit in the Scene without changing what gets uploaded. The preview ends when you save or build.
- `Restore originals` puts back the tags, active states and blueprint ID from before setup.
- Thumbnails are saved in `Assets/Extras/Other/OutfitSwitcher/Thumbnails`, so package updates do not remove them.
- `Tools > Outfit Switcher Self-Test` checks the switching logic on a throwaway avatar and logs the result.
