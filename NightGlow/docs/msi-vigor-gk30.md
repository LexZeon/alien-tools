# MSI Vigor GK30 keyboard

External USB keyboard with 6 RGB zones. Implemented in `src/NightGlow/Core/Lighting/MsiGk30Backend.cs`;
it runs next to the main backend through `CompositeLightingBackend.cs`.

**Status:** verified on a real keyboard (zone order, rainbow direction, brightness, off, what every mode
looks like, NightGlow's rainbow / dim / off path). Which speed byte is fastest is not confirmed yet.

Source of the packet format: the public USB captures attached to OpenRGB issue #2490. Only the format
is used here, no OpenRGB code.

## Device

| | |
|---|---|
| USB | `0DB0:0B30`, product string `MSI GK30 Gaming Keyboard` |
| Lighting collection | interface 1, usage page `0xFF01`, usage `0x01`; output and feature reports 8 bytes |
| Writes | `HidD_SetFeature`, 8 bytes including the report id |

The keyboard keeps its settings without power: a custom pattern was still there after unplugging it for
a few seconds (one test). Whether every report is stored at once, and how often that memory can be
rewritten, is unknown. NightGlow therefore streams no software-effect frames to it
(`LightDevice.AcceptsFrames = false`), skips a report that equals the last one sent, and leaves at least
250 ms between writes.

Streaming frames was tried (custom mode, one report per 250 ms at most) and removed: the zones jump from
color to color and the keyboard flickers. Part of that may have come from NightGlow picking a brightness
step per frame; this was not investigated.

## Report (id `07`)

| Byte | Meaning |
|---|---|
| 0 | `07` (report id) |
| 1 | `FF` |
| 2 | mode: `00` off, `10` static, `20` breathing, `30` rainbow, `40` meteor, `50` ripple, `60` dimming, `70` custom |
| 3 | color index (static, dimming); breathing: index + 1 (`00` = a new color each breath); custom: zones 1 and 2 |
| 4 | direction (rainbow, meteor): `01` = left to right (checked), `00` = right to left; custom: zones 3 and 4 |
| 5 | speed `01`–`03` (`03` assumed fastest, not confirmed); custom: zones 5 and 6 |
| 6 | brightness `01`–`03` (`03` brightest; clearly visible on static colors, hard to see in the rainbow) |
| 7 | `00` |

Color indices: 0 red, 1 yellow, 2 green, 3 cyan, 4 blue, 5 magenta, 6 white. There is no black: a
black color is sent as mode off. In custom mode each zone is one 4-bit index, the first zone of a byte
in the high half. Zone 1 is the leftmost (checked: `07 FF 70 01 23 45 03 00` shows red, yellow, green,
cyan, blue, magenta from left to right). A single zone cannot be turned off, so NightGlow gives a black
zone the color of the nearest lit one.

## What the modes look like (checked on the keyboard)

| Mode | Moves by itself | Colors |
|---|---|---|
| static, custom | no | one color / one per zone |
| breathing | yes, whole keyboard | one chosen color, or a new color each breath (`00`) |
| rainbow | yes, a wave | rainbow only |
| meteor | yes, looks like a long rainbow | rainbow only |
| ripple | only on keys being pressed | rainbow |
| dimming | only on keys being pressed | one chosen color |

Of the modes known from the captures, the only moving one in a chosen color is breathing, with the whole
keyboard in one color. The rainbow looks smooth because the keyboard computes it itself; the LEDs can
evidently show more than the 7 palette colors, but no report that sets other colors is known. MSI's
datasheets (GK30 Combo, GK30 White) only say "RGB lighting effects in 6 areas".

## How NightGlow maps its effects

Seen on the keyboard: static, breathing, the rainbow palette wave, nebula and off. The other rows are
written from the packet format and were not tried one by one.

| NightGlow | Keyboard |
|---|---|
| static, zone colors | static (all zones the same) or custom |
| breathing, pulse, single wave, bounce | breathing in that color |
| morph | breathing in the brighter color |
| dual wave | custom: the two colors alternating over the zones |
| hardware rainbow wave | rainbow, left to right |
| spectrum cycle | breathing, a new color each breath |
| software, rainbow palette | wave → rainbow; plasma, laser → meteor (direction from the effect) |
| software color cycle | breathing, a new color each breath |
| other software effects | three or more hue families (nebula) → breathing with a new color each breath; fewer (aurora, fire, stars) → breathing in the main color |
| dim / off mode | brightness `01` / mode off |
