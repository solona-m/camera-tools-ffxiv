# ADR 0002: Set Parallax DoF's starting values in its memory

## Status

Accepted

## Context

Parallax DoF starts every launch with a Blur Radius of 1.0, a one-metre lens in
FFXIV's units, a Rangefinder Focus of 0, and an Accumulation Interval and Delay
of 1 frame. Together they ruin a stack here; at a delay of 1 the add-on captures samples
before the game has drawn the camera move, which blurs everything. The add-on is
closed, saves its settings nowhere, and offers no interface for setting them.
Telling the user what to type was not enough.

It runs in the same process as the plugin. Disassembling the version current in
December 2026 (sha256 `33c6cfd732b0eb38...`) shows most settings as a static
0x28-byte object in the writable data section:

| Offset | Content |
|---|---|
| `+0x00` | vtable |
| `+0x08` | one byte, 1 when the value still has to be sent to the shader |
| `+0x10` | live value; the slider, the camera steps and the shader all use it |
| `+0x14` | the default that resetting the slider returns to |
| `+0x18` | pointer to its name, e.g. `MMIGCS_BLUR_RADIUS` |
| `+0x20` | element count, 1 |

The accumulation interval and delay are not among them. They are two adjacent
32-bit integers with no name, no reset default and no flag. The code that draws
the window loads the label "Accumulation Interval", the address of each integer
for its slider, and the label "Accumulation Delay", in that order, and loads no
other writable address in between.

## Decision

On connecting, the plugin replaces the factory values of exactly four settings:
`MMIGCS_BLUR_RADIUS` (0.003) and `MMIGCS_FOCUS_DELTA_RATIO` (15), along with their
reset defaults, and the accumulation interval and delay (4 each):

- Named settings are found by name and checked against the whole layout above.
  The accumulation pair is found by the address loads between its two labels.
  No address or version is hardcoded.
- It is all or nothing. Unless all four are recognised with certainty, nothing is
  written and the user is asked to type the values instead. Setting only some
  would still blur, and would silence the Blur Radius warning.
- The user always wins. A value is written only over the exact factory value,
  and only once per loaded add-on. The replaced default is the record of that,
  so it survives plugin reloads without anything being stored. The accumulation
  pair has no default to replace, so it is written only in the run that replaces
  one of the named ones.
- Writes happen on the game thread, outside sessions, while the module is
  pinned. The add-on's files are never touched and none of its code is called.

## Consequences

Easier: a first stack works without knowing about Blur Radius.
Harder: an add-on update that changes the layout switches this off until the
layout is worked out again. One that kept the layout but changed what a field
means would not be noticed. Extending this to other settings, or other add-ons,
needs the same evidence and a new decision.
