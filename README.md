# VPE Player

This is the VPE Player app which loads packaged `.vpe` tables and provides the scene, lighting, render settings, and build assets for the HDRP version of the player.

The table browser, UI Toolkit screens, settings, input bindings, and table lifecycle live in the shared `VisualPinball.Engine.Player` package.

## Requirements

- Unity **6000.5.0f1**, as recorded in [ProjectVersion.txt](ProjectSettings/ProjectVersion.txt).
- HDRP **17.5.0**, resolved through [Packages/manifest.json](Packages/manifest.json).
- Git on `PATH` for Unity's Git package dependencies.

## Local dependencies

Keep this project and its dependencies as siblings under one parent directory. The manifest uses local `file:../../...` package references; cloning this project alone does not provide those packages.

| Sibling repository / package directory | Purpose |
| --- | --- |
| `VisualPinball.Engine.Player` | Shared player UI, settings, input, and table loading |
| `VisualPinball.Engine` | Core engine and Unity integration |
| `VisualPinball.Unity.Hdrp` | HDRP material, light, and render pipeline integration |
| `VisualPinball.Engine.PinMAME` | PinMAME game logic |
| `VisualPinball.Engine.Mpf` | Mission Pinball Framework game logic |
| `VisualPinball.Engine.DMD` | DMD integration |
| `VisualPinball.Unity.VisualScripting` | Visual Scripting game logic |
| `VisualPinball.Unity.WebShow` | Web display integration |
| `VisualPinball.Unity.Assets` | Shared assets referenced by this project |

Unity resolves the remaining registry and Git dependencies from the manifest. If a local package cannot be found, check the sibling directory layout and the package path first. Follow the engine and game logic packages' build instructions when their managed assemblies or native plugins need to be rebuilt.

## Run a table

1. Add this repository's root directory to Unity Hub and open it with the pinned editor version.
2. Let Unity resolve packages and finish importing, then open [Assets/PlayerScene.unity](Assets/PlayerScene.unity).
3. Enter Play mode. Choose your table directory in the player's settings; the default is `Documents/VPE Tables`.
4. Place `.vpe` files directly in that directory. The browser scans the directory's top level.
5. Configure ROM folders for tables that use PinMAME, then select and launch a table from the browser.

The shared package also provides **VPE → Load Test → Launch** for editor testing. Player preferences are saved to `%LOCALAPPDATA%\Visual Pinball Engine - Player\player-config.json` on Windows.

## Environment assets

`Assets/Environment/` is ignored for new files. HDRI textures (`.hdr` and `.exr`) and their Unity metadata are excluded from this repository's history and must be supplied locally. Previously tracked environment props remain in Git.

For a fresh checkout, import your chosen HDRI as a cubemap and assign it to the **HDRI Sky** override in [VPESky.asset](Assets/Settings/RPCore/DefaultSettings/VPESky.asset). The authored scene previously used `Assets/Environment/Abandoned_12k.hdr`; a newly imported texture needs to be assigned explicitly if it has a different asset GUID.

For lighting comparisons, the editor helper in [TestEnvironmentTool.cs](Assets/Editor/TestEnvironmentTool.cs) reads `env-test.json` from the project root. Run **VPE → Setup → Apply Test Environment (runtime)** with a table loaded in Play mode. Its changes apply to that session.

## Build

Open Unity's **Build Profiles**, select the target platform, and include `Assets/PlayerScene.unity`. It is the enabled scene in [EditorBuildSettings.asset](ProjectSettings/EditorBuildSettings.asset).

Before a standalone build, capture the shader variants used by runtime-loaded tables. The shared player package registers `VpeShaderVariantBuildGuard`, which rejects builds when the collection is missing, empty, or absent from **Graphics → Preloaded Shaders**.

1. Choose **VPE → Shaders → Open Shader Tracking Settings**, then clear the currently tracked variants under **Shader Loading**.
2. Enter Play mode and load representative tables. Move the camera so inserts, plastics, ramps, and posts are drawn. Load more tables without clearing to accumulate coverage.
3. Save the tracked variants to `Assets/Settings/VpeResolverVariants.shadervariants`.
4. Choose **VPE → Shaders → Wire Variant Collection Into Preloaded Shaders**.
5. Build and verify the same tables in the standalone player, including transparency, refraction, reflections, and inserts.

Capture at the quality level used by the build; the project's default is **High Fidelity**. The engine's [shader variant guide](../VisualPinball.Engine/VisualPinball.Unity/Documentation~/developer-guide/packaging/shader-variants.md) explains the runtime material requirements and current ray tracing build limitations.

HDRP also has a project-specific [insert shader build guard](Assets/Editor/VpeInsertShaderBuildGuard.cs). Keep both material templates in `Assets/Runtime/Resources/Materials/`: `VpeInsertHybridTemplate.mat` must use `Pinball/Insert Hybrid`, and `VpeInsertCoverTemplate.mat` must use `Pinball/Insert Cover`.

## Where changes belong

Keep shared player behavior in `VisualPinball.Engine.Player`, core and general Unity behavior in `VisualPinball.Engine`, and HDRP integration in `VisualPinball.Unity.Hdrp`. Use this project for its scene, pipeline configuration, environment setup, and HDRP player build assets.

The other player projects are `VisualPinball.Engine.Player.Urp` for URP rendering and `VisualPinball.Engine.Player.TrueTrace` for the experimental TrueTrace integration.

## License

TBD.
