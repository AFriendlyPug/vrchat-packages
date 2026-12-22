# Scene AA

Adds anti-aliasing to the Unity editor's Scene view.

## Installing

1. In ALCOM or the VRChat Creator Companion, add the listing `https://AFriendlyPug.github.io/vrchat-packages/index.json`.
2. Add Scene AA to your project.

If the project has BlueAmulet's SceneAA, remove that first. You only need one.

## Using it

Open `Edit > Project Settings > Quality` and set Anti Aliasing to anything other than Disabled. Every Scene view follows that setting.

To turn it off, set Anti Aliasing to Disabled or remove the package.

## Notes

- Works with the Built-in Render Pipeline, which VRChat uses. It does nothing in URP or HDRP projects.
- MSAA does not work with deferred rendering, so deferred Scene views are left without it.
- It uses Unity's public editor API only. It does not patch the editor or change any project files.
- The idea comes from BlueAmulet's SceneAA. This is a separate implementation that contains none of its code.
