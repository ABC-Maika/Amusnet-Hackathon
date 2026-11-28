# Goat scenario handoff

## Current state

Work is on the `goat-enormous` branch in `My project/Assets/Scenes/Village_orcho.unity`. The scene, scripts, art, and Unity metadata are in the working tree. They have not been committed, pushed, or merged.

The work began as a follow-up to the goat-and-laundry chain. After the goat pulls down the washing line and releases the timber, the butterfly can collect mutant pollen from a special flower and use it to grow the goat. The later timber work added a cottage that collapses when the released logs strike its support.

## Implemented

- **Mutant flower and pollen.** Built a low-poly purple mutant flower and a cloven hoofprint in Blender. Imported the models, made Unity prefabs and materials, and added a green pollen burst. The editable Blender files are in `C:/Users/Valeri/Documents/Mutant Goat Assets` on the authoring machine. The Unity-ready versions are in `Assets/Props/MutantGoat`.
- **Quest unlock and controls.** The flower is visible from the start. Pollen collection unlocks after the washing line falls, the logs are released, and the goat finishes that sequence. Hold Space near the bloom to collect one dose. Release Space, then hold it near the goat's body to apply the dose. The interaction uses the live `ButterflyPollen.Active` emitter.
- **Giant goat.** The same goat grows smoothly to four times its original scale, then patrols four scene waypoints. Hoofprints are placed at alternating hoof plants, aligned to the terrain, and recycled when the cap of 100 is reached.
- **Timber and cottage.** The five log roots are 1.5 times their original scale, and the ramp is wider. When released, the logs are aimed at the new cottage's front support. A qualifying impact replaces the intact cottage with 11 Rigidbody pieces. The cottage's materials are in `Assets/Props/TimberCottage`. Collapsing the cottage is not required to unlock the flower.

## Where to make changes

Paths below are relative to the Unity project, `My project`.

| File or scene object | Responsibility |
| --- | --- |
| `Assets/Scripts/World/GoatLaundryPreview.cs` | Laundry completion flag, mutation handoff, and procedural patrol gait. |
| `Assets/Scripts/World/LaundryGatePreview.cs` | Gate and villager behavior after the goat enters its mutant patrol. |
| `Assets/Scripts/World/MutantGoatQuest.cs` | Pollen pickup and application, growth, terrain following, and hoofprint placement. |
| `Assets/Scripts/World/RollingTimberPreview.cs` | Timber release and optional aim at a cottage support. The previous launch behavior still applies when no support target is assigned. |
| `Assets/Scripts/World/BreakableHouseSupport.cs` | Filters impacts to released timber and spawns physics debris once. |
| `Goat and Laundry Preview → Rolling Timber` | Log references, support target, and launch speed. |
| `Mutant Goat Patrol` and `Breakable Timber Cottage` | Patrol waypoints and the cottage geometry, support, and breakaway pieces. |

## How to verify

1. Open `Village_orcho` directly in Unity and press Play.
2. Pollinate the bedsheet and wait for the goat to topple the washing line and knock the logs loose. Watch for the logs to strike the cottage and break it into pieces.
3. Find the purple mutant flower. Hold Space near the bloom, release Space, then hold it again close to the goat. Check that the goat grows, walks its route, and leaves prints where it steps.

Automated Unity Play Mode checks verified the laundry-to-cottage chain, 11 debris pieces, and the mutant quest afterward in `Village_orcho`. A separate run verified the mutant quest through a temporary MainMenu setup before the cottage was added. The automated runs used headless Unity, so visual framing and presentation still need an in-editor pass.

## Pending

- The checked-in MainMenu configuration still loads `Village`. The new chain is playable by opening `Village_orcho` directly. Integrate it into the default menu flow only if the team wants this scene to be the playable map.
- Review the changes and commit them with their paired Unity `.meta` files before pushing the branch.
