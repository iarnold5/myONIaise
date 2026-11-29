# myONIaise

[Move It – Interior Design Simplified](MoveIt/) is an experimental Oxygen Not Included mod for pausing the colony and relocating buildings, utility lines, and terrain. It supports an immediate undo while paused and a configurable selection limit that defaults to 256 tiles. The current testing build charges no relocation material cost.

## AI-use disclosure

I made this mod with substantial help from OpenAI Codex. I supplied the feature ideas, design feedback, gameplay tests, screenshots, and crash reports. Codex drafted and revised substantial portions of the C# implementation, helped investigate crash logs and game APIs, and wrote portions of the documentation. The toolbar glyph was generated with OpenAI image generation and prepared for use in ONI.

Compilation verifies that the code builds against the local game assemblies. Gameplay interactions, mod compatibility, and the limits of undo still need broader human testing. If you run into a problem or have an idea, please share your game and mod versions, enabled mods, and steps to reproduce it. A screenshot or player log can help when available.

## References and credits

I owe a heartfelt thank-you to the ONI modders whose work gave Move It a head start. I admire the years of patient work and generosity behind these projects. See the [full credits](MoveIt/#credits-and-thanks) and the [included reference and license](references/).

## Build and license

See [Move It](MoveIt/) for local installation, build instructions, controls, and limitations. The game and its managed assemblies are required to build the mod. The repository contains the mod source and its own assets.

The original Move It code is available under the [MIT license](LICENSE). The vendored Blueprints reference retains [Mayall's MIT notice](references/Mayall-Blueprints/LICENSE). Move It reuses ONI's built-in toolbar frame at runtime. The separate arrow glyph was generated with OpenAI image generation. [OpenAI terms of use](https://openai.com/policies/terms-of-use/)

This is an independent community project. [Klei's mod and UGC guidelines](https://support.klei.com/hc/en-us/articles/27787028069012-General-Mod-and-UGC-Guidelines)
