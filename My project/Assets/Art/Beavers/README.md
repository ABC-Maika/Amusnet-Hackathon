# Beaver Valley assets

Unity 6 (6000.6), URP. Distances are in metres and FBXs are Y-up. The pack contains original geometry, textures, and synthesized audio.

## Models

| Asset (Models/) | Triangles | Pivot (Unity local) | Animation clips |
| --- | ---: | --- | --- |
| Beaver.fbx | 1,872 | Base centre (0, 0, 0) | Idle, Waddle Walk, Gnaw Log, Carry Log, Tail Slap, Panic Run, Tumble |
| Beaver Carry Twig.fbx | 142 | Base centre (0, 0, 0) | None |
| Dam Intact.fbx | 32,440 | Base centre (0, 0, 0) with ten child pivots at their chunk centres | None |
| Dam Half Collapsed.fbx | 29,868 | Base centre (0, 0, 0) with timbers retaining their chunk pivots | None |
| Beaver Lodge.fbx | 4,908 | Base centre (0, 0, 0) | None |
| Tsunami Curl.fbx | 992 | Base centre (0, 0, 0) | None |
| Flood Plane.fbx | 480 | Base centre (0, 0, 0) | None |
| Millpond Surface.fbx | 280 | Base centre (0, 0, 0) | None |
| Broken Dam Waterfall.fbx | 312 | Base centre (0, 0, 0) | None |
| Muddy Bank.fbx | 970 | Base centre (0, 0, 0) | None |
| Cattails and Reeds.fbx | 644 | Base centre (0, 0, 0) | None |
| Cut Log.fbx | 128 | Base centre (0, 0, 0) | None |
| Dam Chunk Base Centre.fbx | 3,244 | Chunk bounds centre (0, 0, 0) | None |
| Dam Chunk Base Far Left.fbx | 3,244 | Chunk bounds centre (0, 0, 0) | None |
| Dam Chunk Base Far Right.fbx | 3,244 | Chunk bounds centre (0, 0, 0) | None |
| Dam Chunk Base Left.fbx | 3,244 | Chunk bounds centre (0, 0, 0) | None |
| Dam Chunk Base Right.fbx | 3,244 | Chunk bounds centre (0, 0, 0) | None |
| Dam Chunk Crown Centre.fbx | 3,244 | Chunk bounds centre (0, 0, 0) | None |
| Dam Chunk Crown Far Left.fbx | 3,244 | Chunk bounds centre (0, 0, 0) | None |
| Dam Chunk Crown Far Right.fbx | 3,244 | Chunk bounds centre (0, 0, 0) | None |
| Dam Chunk Crown Left.fbx | 3,244 | Chunk bounds centre (0, 0, 0) | None |
| Dam Chunk Crown Right.fbx | 3,244 | Chunk bounds centre (0, 0, 0) | None |
| Debris Branch Bundle.fbx | 360 | Base centre (0, 0, 0) | None |
| Debris Broken Log.fbx | 218 | Base centre (0, 0, 0) | None |
| Debris Forked Branch.fbx | 160 | Base centre (0, 0, 0) | None |
| Debris Mud Clump.fbx | 224 | Base centre (0, 0, 0) | None |
| Debris Mud and Stones.fbx | 444 | Base centre (0, 0, 0) | None |
| Debris Split Log.fbx | 218 | Base centre (0, 0, 0) | None |
| Gnawed Stump 1.fbx | 460 | Base centre (0, 0, 0) | None |
| Gnawed Stump 2.fbx | 460 | Base centre (0, 0, 0) | None |
| Lily Pads.fbx | 292 | Base centre (0, 0, 0) | None |
| Reeds Short Fan.fbx | 240 | Base centre (0, 0, 0) | None |
| Reeds Tall Clump.fbx | 360 | Base centre (0, 0, 0) | None |

The beaver is 1.20 m long. Swap Beaver Brown, Beaver Dark, or Beaver Light in its single material slot. Attach Beaver Carry Twig.fbx to the Carry Socket bone for Carry Log. Gnaw Log is posed for a separate log near the muzzle.

The intact dam measures 28 x 5 m across the valley and vertically. The upstream face is packed with mud. The downstream face exposes angled logs and branches. The assembled FBX places the ten chunks. The individual FBXs share their local pivots. The half-collapsed model opens a spillway through the crown.

The tsunami curl measures 40 x 9 m across the crest and vertically. Its water material expects UV0 to run from the rear apron over the crest to the lip. Place WaveSpray along the crest. The flood plane has a foaming perimeter and the waterfall piece is sized for the breached spillway.

## Animation FBXs

Use a Generic Animator on Beaver.fbx. The clip FBXs use the same fourteen-bone hierarchy and contain zero mesh triangles. Their rig pivot is the base centre (0, 0, 0). Walk, carry, and run are in place.

| Asset (Animations/) | Clip | Duration | Playback |
| --- | --- | ---: | --- |
| Beaver Idle.fbx | Idle | 2.40 s | Loop |
| Beaver Waddle Walk.fbx | Waddle Walk | 1.20 s | Loop |
| Beaver Gnaw Log.fbx | Gnaw Log | 1.60 s | Loop |
| Beaver Carry Log.fbx | Carry Log | 1.33 s | Loop |
| Beaver Tail Slap.fbx | Tail Slap | 1.47 s | One-shot |
| Beaver Panic Run.fbx | Panic Run | 0.73 s | Loop |
| Beaver Tumble.fbx | Tumble | 1.60 s | One-shot |

## Particles and textures

| Asset | Triangles or dimensions | Pivot | Animation |
| --- | --- | --- | --- |
| VFX/DamExplosion.prefab | 3 billboard emitters, 2 tris per particle | Blast origin (0, 0, 0) | One-shot, one 4 x 4 flipbook |
| VFX/WaveSpray.prefab | 2 billboard emitters, 2 tris per particle | Crest centre (0, 0, 0) | Continuous spray and foam, one 4 x 4 flipbook |
| VFX/WaterImpact.prefab | 2 billboard emitters, 2 tris per particle | Water contact (0, 0, 0) | One-shot, one 4 x 4 flipbook |
| Textures/Beaver Brown Palette.png | 128 x 128 | None | None |
| Textures/Beaver Dark Palette.png | 128 x 128 | None | None |
| Textures/Beaver Light Palette.png | 128 x 128 | None | None |
| Textures/Dust Debris Puff 4x4.png | 512 x 512 | Tile centre | 16 frames, read left to right and top to bottom |
| Textures/Mud Splash.png | 128 x 128 | Sprite centre | None |
| Textures/Water Foam.png | 128 x 128 | Sprite centre | None |
| Textures/Water Splash and Spray 4x4.png | 512 x 512 | Tile centre | 16 frames, read left to right and top to bottom |
| Textures/Wood Splinter.png | 128 x 128 | Sprite centre | None |

## Materials

Materials and the Shader Graph have no mesh triangles, pivots, or animation clips. Water motion runs in the graph.

| Asset (Materials/) | Type |
| --- | --- |
| Bark Honey.mat | URP/Lit |
| Bark Moss.mat | URP/Lit |
| Bark Shade.mat | URP/Lit |
| Beaver Brown.mat | URP/Lit |
| Beaver Dark.mat | URP/Lit |
| Beaver Light.mat | URP/Lit |
| Cattail.mat | URP/Lit |
| Falls Water.mat | Valley Water Shader Graph material |
| Flood Water.mat | Valley Water Shader Graph material |
| Grass Reed Light.mat | URP/Lit |
| Grass Reed.mat | URP/Lit |
| Lily Bloom.mat | URP/Lit |
| Lily Centre.mat | URP/Lit |
| Lily Leaf.mat | URP/Lit |
| Lily Turn.mat | URP/Lit |
| Mud Bank.mat | URP/Lit |
| Mud Silt.mat | URP/Lit |
| Mud Wet.mat | URP/Lit |
| Pond Water.mat | Valley Water Shader Graph material |
| Rock Slate.mat | URP/Lit |
| Twig.mat | URP/Lit |
| Valley Water.shadergraph | Transparent URP Lit Shader Graph |
| VFX Dust Puff.mat | URP Particles/Lit |
| VFX Mud Splash.mat | URP Particles/Lit |
| VFX Water Foam.mat | URP Particles/Lit |
| VFX Water Spray.mat | URP Particles/Lit |
| VFX Wood Splinter.mat | URP Particles/Lit |
| Wave Water.mat | Valley Water Shader Graph material |
| Wood End Ring.mat | URP/Lit |
| Wood End.mat | URP/Lit |

Valley Water.shadergraph exposes Profile, Speed, and Opacity. Its material presets set crest foam for the curl, perimeter foam for flood and pond, and moving whitewater for the falls.

## Audio

All files are original synthesized stereo Ogg Vorbis at 48 kHz. Audio assets have no triangles, pivots, or animation clips.

| Asset (Audio/) | Length | Playback |
| --- | ---: | --- |
| Dam Explosion.ogg | 3.40 s | One-shot. |
| Log Creak.ogg | 1.80 s | One-shot. |
| Log Crack.ogg | 0.67 s | One-shot. |
| Rushing Water Loop.ogg | 12.00 s | Seamless loop. Ramp gain and pitch as the surge approaches. |
| Tsunami Rumble Build.ogg | 6.50 s | One-shot build toward the crash. |
| Big Water Crash.ogg | 4.25 s | One-shot. |
| Beaver Squeak.ogg | 0.58 s | One-shot. |
| Beaver Panic Chatter.ogg | 1.62 s | One-shot. |
| Valley Reveal Stinger.ogg | 2.12 s | One-shot. |

## Verification

All FBXs were round-trip imported in Blender to check triangle counts, dimensions, chunk pivots, skeleton, and keyed motion. The nine Oggs were opened and their sample counts verified with libvorbisfile.

An isolated Unity 6000.6 batch import verified the beaver skin and material remap, seven named clips, ten dam children, wave mesh, Shader Graph and water material, all three particle prefabs and their textures, and Ogg import. The water function also compiled to Direct3D pixel shader bytecode. In-scene lighting and effect playback were not tested.
