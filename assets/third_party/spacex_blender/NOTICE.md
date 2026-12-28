# SpaceX-Blender models

- Author: El Próximo Framework en el Espacio
- Repository: https://github.com/elproximoframework/SpaceX-Blender
- Commit: a13f09be10481be06fbc4b7763bb5078a0541944
- Source files: `starbase/pad2_complex_assembly.blend` and `starbase/ship_v3_modular.blend`

All were converted to glTF first. The first file gives two models. `starbase_pad2.glb` is the pad, joined into moving pieces
with `tools/assets/pack_starbase_pad2.py`. `starbase_site.glb` is the equipment around it (the objects named
`LS_*`), put on the OpenStreetMap positions of the real site with `tools/assets/pack_starbase_site.py`. The
second file gives `starship_details.glb`: engines, engine bay and small hull parts, joined with
`tools/assets/pack_starship_details.py`. Shapes are the author's.

Used with the permission of the author, as told to the owner of this project on 2026-12-27. These files are
**not** covered by the MIT licence of this project: ask the author before you use them elsewhere.
