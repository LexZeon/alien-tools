# MSI Vigor GK30 keyboard

External USB keyboard with 6 RGB zones. Implemented in `src/NightGlow/Core/Lighting/MsiGk30Backend.cs`;
it runs next to the main backend through `CompositeLightingBackend.cs`.

**Status:** verified on a real keyboard (zone order, rainbow direction, brightness, off, NightGlow's
rainbow / dim / off path). Which speed byte is fastest is not confirmed yet.

Source of the packet format: the public USB captures attached to OpenRGB issue #2490. Only the format
is used here, no OpenRGB code.

## Device

| | |
|---|---|
| USB | `0DB0:0B30`, product string `MSI GK30 Gaming Keyboard` |
| Lighting collection | interface 1, usage page `0xFF01`, usage `0x01`; output and feature reports 8 bytes |
| Writes | `HidD_SetFeature`, 8 bytes including the report id |

The keyboard saves every setting it receives. NightGlow therefore never streams software-effect frames
to it (`LightDevice.AcceptsFrames = false`), skips a report that equals the last one sent, and leaves
at least 250 ms between writes.

## Report (id `07`)

| Byte | Meaning |
|---|---|
| 0 | `07` (report id) |
| 1 | `FF` |
| 2 | mode: `00` off, `10` static, `20` breathing, `30` rainbow, `40` meteor, `50` ripple, `60` dimming, `70` custom |
| 3 | color index (static, dimming); breathing: index + 1 (`00` = random colors); custom: zones 1 and 2 |
| 4 | direction (rainbow, meteor): `01` = left to right (checked), `00` = right to left; custom: zones 3 and 4 |
| 5 | speed `01`–`03` (`03` assumed fastest, not confirmed); custom: zones 5 and 6 |
| 6 | brightness `01`–`03` (`03` brightest; clearly visible on static colors, hard to see in the rainbow) |
| 7 | `00` |

Color indices: 0 red, 1 yellow, 2 green, 3 cyan, 4 blue, 5 magenta, 6 white. There is no black: a
black color is sent as mode off. In custom mode each zone is one 4-bit index, the first zone of a byte
in the high half. Zone 1 is the leftmost (checked: `07 FF 70 01 23 45 03 00` shows red, yellow, green,
cyan, blue, magenta from left to right). A single zone cannot be turned off, so NightGlow gives a black
zone the color of the nearest lit one.

## How NightGlow maps its effects

| NightGlow | Keyboard |
|---|---|
| static, zone colors | static (all zones the same) or custom |
| breathing, pulse, morph | breathing in one color (the brighter one for two-color effects) |
| hardware rainbow wave, spectrum | rainbow, left to right |
| single / dual wave, laser | meteor |
| bounce | ripple |
| software effects | a firmware stand-in: ripples → ripple, laser → meteor, palettes with three or more hues → rainbow, others → breathing in their main color |
| dim / off mode | brightness `01` / mode off |
