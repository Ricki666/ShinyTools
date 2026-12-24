# ShinyTools

A better inventory for **Crab Game**. Browse and filter your items, see what your shinies are worth, save full outfits, switch outfits from any lobby and check what everyone else is wearing.

Made by **Ricki666**.

![Inventory](docs/inventory.jpg)

## Features

**Inventory browser** (open the game's Inventory, then press `F6`)
- Search by name, color or rarity
- Filter by slot, shiny / no shiny, shiny range (0.4 to 1.0), item rarity, color rarity, color and minimum value
- Sort by rarity, shiny, value, overall score, color rarity, name, color or type
- Stack duplicates, and remove any active filter with one click
- Item details: color rarity, shiny rank ("#1 of 233"), how many copies you own, Holiday 2021 tag and estimated value
- Steam Market button and the current lowest listing

**Value estimates**
- Steam's lowest price for most items is a few cents, which isn't what people trade them for. ShinyTools estimates trade values from rules you can edit: rarity, shiny level, color (pink, black and golden are worth more), Holiday 2021 items, golden hair and fixed prices for known items.
- Set your own price for any item in game with **Set price**. Your prices always win over the rules.
- The game's own inventory grid and tooltips show the estimate too.

**Outfits**
- Try items on (`P` or double click) without equipping them, and press `R` to go back
- Save complete outfits (hat, hair, face, top, back, shoes), preview them, reorder them, equip them in one click
- Press `F7` in a lobby or in the menu for a quick outfit menu. Click an outfit or press `1`-`9` to wear it.
- Outfits you wear are saved, so they are still on after a restart

![Outfits](docs/outfits.jpg)

**Drip Inspector**
- Press `F8` in a lobby to see every player, sorted by how much their outfit is worth
- Click a player to see each piece with its color, shiny, estimated value and how many you own
- Managing a player from the game's own player list (the three dots) opens their drip next to it
- Buttons for their Steam inventory and profile, and Copy for a text summary you can paste in Discord
- Players who just joined can show "waiting for items" until the game receives their cosmetics

**Stats**
- Crates opened and what came out of them, shiny histogram, your most valuable items

**Shiny fix included**
- On PCs that use a comma for decimals, the game shows a 0.6 shiny as 500%. ShinyTools fixes that, so you don't need [ShinyFix](https://github.com/Ricki666/ShinyFix) as well.

## Install

1. Install [BepInEx 6 IL2CPP build be.577](https://builds.bepinex.dev/projects/bepinex_be) for Crab Game, then run the game once.
2. Download `ShinyTools.dll` from [Releases](../../releases/latest).
3. Put it in `Crab Game/BepInEx/plugins/`.
4. If you have `ShinyFix.dll` there, you can delete it.

## Keys

| Key | What it does |
| --- | --- |
| `F6` | Open ShinyTools (with the game's Inventory open) |
| `F7` | Quick outfit menu (menu and lobbies) |
| `F8` | Drip Inspector |
| `1`-`9` | Wear an outfit while the quick menu is open |
| `P` | Try on the hovered or selected item |
| `R` | Go back to your equipped outfit |
| `Esc` | Close the quick menu or the Drip Inspector |

You can change them in `BepInEx/config/ricki666.shinytools.cfg`.

## Value rules

Rules live in `BepInEx/config/ShinyTools/value_rules.txt`. Edit it and press **Reload rules** in the Stats tab. Prices are in EUR, written as `low-high` or a single number.

```ini
[shiny]
Common = 3-6           # value of a 0.4 shiny, scales up to x2 at 1.0
Legendary = 100-150

[colors]
pink = 2.0
black = 2.0
golden = 4.0

[holiday]
min = 80
max = 400
items = Santa's Beard, Santa's Hat, Elf Shoes, ...

[fixed]
Golden Fedora = 300-450
Elf Shoes shiny = 170-200
Brick (Creme) shiny = 200
```

These are estimates to help you trade, not real market data. If a value looks wrong, set your own price or fix the rule.

## Files

Everything ShinyTools saves is in `BepInEx/config/ShinyTools/`:
`outfits.txt`, `value_rules.txt`, `my_prices.txt`, `filters.txt`, `crate_stats.txt`, `crate_log.csv`, `market_quotes.txt`.

## Build

The source is in `src/ShinyTools.cs`. Compile it as a .NET Framework 4.x class library against the game's `BepInEx/core`, `BepInEx/unhollowed` and `mono/Managed` assemblies.

## License

MIT. See [LICENSE](LICENSE).
