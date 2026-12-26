# DigitalHUD

*Your gauges, but digital.*

A digital HUD for Torpedia. The Ballast Tanks, Battery, Helm, Minimap and Sonar panels share one style, and the numbers you actually need are right there.

Version 1.0.1. Made for Torpedia 0.1.6091 and [TorpediaML](https://github.com/NitroEvil/TorpediaML) 0.6.0.

It only reads the game: nothing in your vessel or your save changes.

## The panels

**Ballast & Depth.** The ballast level with the neutral level (blue line) and the target (white tick). Beside it:

| | |
|---|---|
| Depth, Strain | Green up to 80% of what the hull can take, yellow up to 100%, red above. The depth takes the colour of the strain when that is worse |
| Hull rating, Seabed | Always light blue: they are there to compare with |
| VS | Vertical speed |
| Trim | Green arrow up, red arrow down, white for neutral |
| AUTO | Only with an Advanced Helm, which holds your depth by itself when the trim is almost zero. Grey outline: not holding. Filled green: holding. The game only does it while someone operates the helm. It is a light, not a button: the game has no switch for it |

Strain is the real pressure on the weakest piece of hull. The hull rating is the game's own estimate for the weakest material: depth is measured near the middle of the vessel, and its lowest parts are deeper, so a tall one can reach 100% well before that number. Trust the strain.

**Battery & Fuel.** Charge, time left (or time until full), draw, supply and fuel. Times are in days and hours. Fuel is how long the fuel *inside* your running generators lasts, not what you have in storage; with more than one running, it shows the first that runs dry. `0 min` means switched on but empty, `---` means that no fuelled generator is running. Hover the panel for each generator.

**Helm.** Marks light up from the centre towards the side you are moving to, from 0.1 to 10 m/s, with more room for the small speeds.

**Minimap.** The seabed in lit blocks: bright where you can see now, dim where you have been, dots where you have not. Wrecks and bases are white. Cave entrances that you have already seen are amber. A scale on the side gives the depth in metres. Clicking and dragging work as before.

**Sonar.** One colour and a block for every echo, with the same range and the same echoes as the game. The Mk I cannot tell things apart. On the Mk II the size of a block tells: small for rock, medium for deposits, big for threats.

## Settings

- Each of the five panels can be switched off: the game's own comes back.
- Battery time turns yellow below 6 hours and red below 2. Fuel time turns yellow below 12 hours and red below 4. Both can be changed.

- **Minimap: close-up on deep maps**, off by default. The map always shows the whole depth of the level, so on a deep one the blocks are coarse. With this on it follows your vessel and shows about 100 m from top to bottom, in much finer blocks. You see less of the level at once: drag with the middle mouse button to look around, as in the game. Shallow maps do not change.

### Experimental: more than one generator

Off by default. Turn on **EXPERIMENTAL - More than one generator** in the mod settings and:

- a small label appears above each generator that is running out of fuel, yellow or red like the panel, with its own time left. An empty one that is still switched on says `EMPTY`. Those with plenty of fuel have no label;
- the Battery panel says how many are on (`FUEL X3`) and counts the empty ones too: `0 min` means that at least one has run dry;
- the list you get when you hover the panel starts with the first to run dry.

It has not been tested much with many generators: beta testers are welcome.

## Good to know

- **The fuel time is not the game's "Fuel Time Left", on purpose.** In Torpedia 0.1.6091 a generator runs twice on every tick: it burns twice the fuel, and charges twice as much, as the game says. DigitalHUD shows the real time. When the batteries are full a generator slows down, so its fuel lasts longer.
- One block of the minimap covers several metres. A narrow cave can be missing from it, but its entrance is marked.
- With two separate cable networks, the battery time is for all the batteries together.

## With other mods

Checked by reading their code, not by playing with all of them:

- **Large Sonar**: the digital screen grows with it.
- **Better Cave Diving**: zooming the minimap works, and shows finer blocks. The close-up above steps aside, as that mod has its own zoom.
- **Depth Hold**: its dial stays as it is. Its mark on the depth dial is hidden, because the ballast gauge is there now.
- **Advanced Hull Equipment**: the dark areas it draws on the sonar are a little smaller than the digital ring.

## Install

Unpack the `DigitalHUD` folder of the download into `Documents\My Games\Torpedia\Mods`, start the game with `TorpediaML.exe` and turn on **DigitalHUD**.

To remove it, just turn it off or delete the folder.

If something looks wrong, the lines that start with `[hud]` in `Documents\My Games\Torpedia\Logs\TorpediaML.log` say what the mod is doing.

To build it yourself, extract the game references with `TorpediaML.exe --extract-refs <folder>` and run `compila.ps1`.

## Credits

By ajeje, under the MIT License. I'm not a programmer: this mod exists thanks to Claude (Anthropic's AI). We made it as a tandem: Claude handled the coding, I did the design and the beta testing.
