# MSI "MysticLight MS-1609" keyboard controller

Notebook keyboard lighting of the MSI Prestige N16 Flip AI+ (NVIDIA RTX Spark, Windows on Arm).
4-zone RGB. Implemented in `src/NightGlow/Core/Lighting/MsiLightingBackend.cs`.

**Status:** packet format confirmed against what MSI Center S sends; not yet run on the hardware by NightGlow.

## Device

| | |
|---|---|
| USB | `1462:1609` (MSI's software treats `0DB0:1604` the same way) |
| Product string | `MysticLight MS-1609` |
| HID collection | usage page `0x00FF`, usage `0x01`; input/output/feature reports 64 bytes |
| Writes | `HidD_SetFeature`, 64-byte buffer including the report id |

After every write MSI's software reads feature report `01` (result unused). The read-back always echoes
the last effect command, whatever report id is asked, so it cannot be used to read the state.

## Commands (report id `02`)

Every change is two reports: select keys, then the effect for them.

**Select keys** — `02 01` + a 256-bit key bitmap (32 bytes, bit n = byte `n>>3`, bit `n&7`), rest zero.
- whole keyboard: the 32 bitmap bytes all `FF`
- zone 0..3: only byte 2 set, to `01` / `02` / `04` / `08`

**Effect** — `02 02`, then:

| Byte | Meaning |
|---|---|
| 2 | effect: 0 off, 1 static, 2 breathing, 3 color cycle, 4 wave |
| 3–4 | speed = seconds × 100, little endian (static/off: 0) |
| 5, 6 | 0 |
| 7 | wavelength × 10 (wave: `0F`, others 0) |
| 8 | 1 (horizontal) |
| 9 | wave: 1 = left to right, 0 = right to left; color cycle: 0 = rainbow |
| 10 + 4i … 13 + 4i | color stop i: position 0–100, R, G, B |

Speeds MSI uses (slow / medium / fast): breathing and color cycle 800 / 600 / 400; wave 700 / 500 / 300.

Custom colors: N colors at positions `(100 / N) × k`, then one more stop at 100 with the first color
(one color red = `00 FF 00 00`, `64 FF 00 00`). MSI's rainbow is 7 fixed stops
(0 red, 17 yellow, 33 green, 50 cyan, 67 blue, 83 magenta, 100 red), sent zone by zone.

There is no brightness command: colors are scaled.

## Never sent by NightGlow

- `02 A0` — save to firmware
- `02 FF` — reset the microcontroller
- `03`, `04`, `B0`, `B1` (sync / brightness commands that MSI's software never sends to this controller)

## Notes

- Zone order on the keyboard (bit 0 = left?) still has to be confirmed by looking at the keys; the
  Lights page can reorder zones.
- Software effects write each changed zone (select + static) at most every 40 ms. MSI's software never
  streams frames like this, so the rate is to be checked on the hardware.
- MSI Center S keeps a background service (`MSI_Center_S_Server_MysticLight.exe`) that re-applies its
  own lighting when its UI applies a change.
