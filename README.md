# Visual Pinball Engine Player

That's the player app that loads and plays `.vpe` tables.

## Shader variants (read before shipping a new table)

Tables render correctly in the editor but break in a standalone build unless the shader
variants the HDRP resolver produces at runtime are shipped in a preloaded
`ShaderVariantCollection`. The background and the full reasoning are in the engine docs:
`../VisualPinball.Engine/VisualPinball.Unity/Documentation~/developer-guide/packaging/shader-variants.md`.

This project's pieces:

- **Collection:** `Assets/Settings/VpeResolverVariants.shadervariants`, referenced from
  *Project Settings → Graphics → Preloaded Shaders*.
- **Build guard:** `Assets/Editor/VpeShaderVariants.cs` fails a standalone build if the
  collection is missing, empty, or not preloaded.

### Capturing variants for a new table

1. `VPE → Shaders → Open Shader Tracking Settings` → in the shader-loading section, **Clear**
   the tracked set.
2. Enter play mode and load the table (`VPE → Load Test → Launch`). Move the camera so every
   insert, plastic, ramp, and post is drawn — only drawn variants get recorded. Load more
   tables in the same session without clearing to accumulate coverage.
3. *Save to asset…* to `Assets/Settings/VpeResolverVariants.shadervariants`.
4. `VPE → Shaders → Wire Variant Collection Into Preloaded Shaders`.
5. Rebuild and verify the table renders correctly.

Capture while the editor is on the **same quality level the build ships** (High Fidelity).
Ray tracing is intentionally kept out of player builds for now — see the engine doc above.

# License

TBD