# Offline WorldSmith catalogues

For worldsmith by worldsmithh in BigGoose. These are text indexes only.
Source: [Kerosene data](https://github.com/ACDevkit/Kerosene/tree/e102f652e4f4dc2cdefc282a59415541ebf10a07/data)
(ACDevkit and contributors, MIT, see Kerosene-LICENSE.txt).
Validated against the 32-bit Hash columns of [vehicles.json and peds.json](https://github.com/DurtyFree/gta-vi-data-dumps) for 1.0.2.1.

Take the first occurrence of each lowercase model name (second pipe-separated field).
Keep matches to the corresponding 32-bit JOAAT set. Exclude cr-prefixed models
as the WorldSmith people menu does. The 64-bit key is the low word of
MurmurHash3 x64 128, seed 0, on ASCII model names. Vehicle names must remain
bare for garage lookups. The size column is an estimated spacing hint, not
measured geometry (12 for planes, helicopters, trailers/trains and boats,
6 otherwise). Ped rows use key, JOAAT and model, separated by tabs.
WorldSmith uses fields one and three. The indexes do not guarantee that
each model will spawn. Test with a player on foot in an open area.
