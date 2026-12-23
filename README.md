# Kill'em All

## Install

Download the zip from one of the releases, unpack and place the unpacked folder in the Rimworld mods folder. 

For the 1.7 local build, extract `KillEmAll-1.7.zip` into
RimWorld's `Mods` folder. Enable **Harmony** and **Kill'em All**.

## Using auto-draft in RimWorld 1.7

1. Select a colonist and turn on its **Auto-draft** button. Selecting several
   colonists toggles each one.
2. In **Options > Mod settings > Kill'em All**, turn auto-draft on or off and set
   the detection distance from the Home area (0-100 tiles, default 30). The
   distance applies to every settlement. Enable **Also draft when raiders begin
   their assault** to mobilize the same colonists as soon as raiders switch to
   the attack, even outside that distance. Raids already attacking are detected
   when you load a save or turn the option on.
3. Choose **Assault** or **Defend** for newly auto-drafted colonists.
   Assault is the default. Colonists you already drafted keep their orders.
4. **Defend** uses the painted Home area by default. To set a different
   defensive line, paint an allowed area, open **Manage areas**, and click
   the shield beside it. An empty or deleted selection falls back to Home.
   Each map has its own selection.
5. Ranged defenders stay inside the line and can fire at enemies beyond it
   when they have range and line of sight. A ranged defender attacked in melee
   steps back up to eight tiles inside the line. Melee defenders engage enemies
   in the selected area first. If they cannot engage there, they can move
   through Home to fight an enemy inside Home, then return to the line.
   While waiting for enemies to enter, melee defenders exposed to ranged
   fire look up to eight tiles away inside the line for a spot out of sight.
   If they cannot break line of sight, they look for better cover.
   The extra detection distance only triggers the alarm. If both areas are
   empty, defenders hold position.
6. Press **F** or click **Kill'em All** on a defender to switch to a manual
   assault. Press again to stop assaulting. Manually promoted colonists stay
   drafted until you undraft them. The key can be changed in game settings.

Once the enabled triggers are clear for 10 seconds at normal speed,
automatically drafted colonists stand down. A colonist who recovers from
being downed or from a mental break can rejoin an ongoing alarm. Turning
off Kill'em All or undrafting a colonist yourself excludes that colonist
for the rest of the alarm.

Automatic hazard evasion is enabled by default in **Mod settings >
Kill'em All**. Both assaulting and defending pawns immediately dodge incoming
explosive projectiles (grenades, rockets, mortars, molotovs), burning fuses,
ground fire, and tox gas (unless immune). Defenders stay inside their defense
line whenever a safe spot exists there, and otherwise temporarily step outside
until the hazard clears. Pawns with no safe spot in reach keep fighting. A move
you order directly is never interrupted, and queued orders resume after a dodge.

## Contributing

Translations are always very welcome. Just create a pull request.

## Building for RimWorld 1.7

From the repository root, use the .NET 10 SDK to build against the pinned
RimWorld unstable reference assemblies and Harmony 3:

```powershell
dotnet build Source/KillEmAll/KillEmAll.sln -c 1.7
```

The output DLL is `1.7/Assemblies/KillEmAll.dll`. The 1.7 folder
contains the base game, official DLC and third-party think-tree patches. In-game testing requires
RimWorld's Steam `unstable` branch and the Harmony mod.

## Licence
Feel free to add this mod to modpacks or to use the code or icons for other projects. 
Do however not release exact copies of my project, or exact copies with minor adjustments without my consent.
Code is derivate from Ludeon Studio.
