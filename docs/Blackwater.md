# BLACKWATER

## Game Design Document v1.0

**Genre:** Open-world first-person action-horror adventure
**Engine:** Godot, C#
**Rendering:** Forward+
**Platform:** PC
**Game mode:** Single-player
**Target playtime:** 5–8 hours
**World size:** Approximately 4 × 4 km

***

## 1\. Project Vision

BLACKWATER is a first-person open-world horror adventure inspired by the core gameplay loop of Choo-Choo Charles, featuring an original setting, story, characters, vehicle and monster.
The player explores an isolated swamp region aboard a small armed riverboat, meets eccentric inhabitants, completes quests, collects metal scrap, discovers upgrade blueprints and gradually prepares for a final confrontation with a monstrous creature inhabiting the waterways.
The game combines:

* Atmospheric horror
* Open-world exploration
* Vehicle-based combat
* Character-driven quests
* Dark and absurd humor
* Environmental storytelling
* Satisfying vehicle progression
* Stylized chibi characters
* Modern atmospheric rendering

The objective is to create a complete, enjoyable adventure with a beginning, progression and ending, rather than a survival simulation or a technology demonstration.

***

## 2\. External Repositories

### BadCharacters

[https://github.com/badsadcode/BadCharacters](https://github.com/badsadcode/BadCharacters)
Use the existing BadCharacters generator to create human NPCs in its **Chibi style**.
Important requirements:

* Do not modify the BadCharacters repository.
* Do not change its generator, existing assets, styles or functionality.
* Use its existing generation and export capabilities.
* Generated character assets should be stored within the Blackwater project.
* Any game-specific animation controllers, behaviors, dialogue systems or adaptations must exist within Blackwater.
* Generate visually distinctive characters using the available clothing, accessories and appearance options.
* Preserve the recognizable Chibi proportions.

### The River

[https://github.com/badsadcode/river](https://github.com/badsadcode/river)
Inspect the existing river rendering technology and water shaders from The River project.
Reuse or adapt suitable water shaders and related rendering assets for Blackwater.
All necessary adaptations should be made within the Blackwater project. Do not modify the original River repository.
Inspect both repositories before deciding how their existing technology can be integrated. Do not assume unavailable functionality exists.

***

## 3\. Core Gameplay Loop

The fundamental gameplay loop should remain close to the structure of Choo-Choo Charles.

1. Navigate the swamp aboard the player's boat.
2. Discover a settlement or point of interest.
3. Dock the boat.
4. Disembark and explore on foot.
5. Find and talk to NPCs.
6. Accept quests.
7. Explore dangerous locations.
8. Collect metal scrap and quest items.
9. Complete quests and receive rewards.
10. Discover new weapons and upgrade blueprints.
11. Upgrade the boat.
12. Survive encounters with the main creature.
13. Progress through the main storyline.
14. Prepare for the final confrontation.

The player should always have several possible destinations and activities available.
The game should encourage exploration without overwhelming the player with complicated systems.

***

## 4\. Setting

Blackwater County is an isolated swamp region in a fictional rural American setting.
Once home to a prosperous logging, fishing and industrial community, the region has gradually become abandoned following a series of unexplained incidents.
Entire boats disappeared.
Fishermen reported strange movements beneath the water.
Livestock vanished.
An industrial research facility was suddenly evacuated.
The remaining residents have become isolated, eccentric and strangely accustomed to the horror surrounding them.
Most refuse to leave.
Some believe the creature is a punishment.
Others believe it is an industrial accident.
A few are convinced it is simply an unusually large fish and are deeply offended by anyone suggesting otherwise.
The player arrives after receiving a letter from a local resident requesting assistance.

***

## 5\. World Design

Create a handcrafted open world approximately 4 × 4 km in size.
The generated Blackwater world map should serve as the visual and geographical reference for the world.
The environment consists of interconnected navigable waterways, smaller canals, swamps, islands and accessible areas of dry terrain.
The waterways form the primary transportation network.

### Environment Features

* Dense cypress forests
* Murky swamp water
* Hanging moss
* Flooded woodland
* Wooden docks
* Abandoned fishing cabins
* Industrial ruins
* Muddy paths
* Boardwalks
* Wooden bridges
* Underground facilities
* Abandoned machinery
* Isolated settlements
* Small islands
* Hidden exploration areas

The environment should feel detailed and atmospheric without becoming excessively large or empty.

### Main Points of Interest

| Location | Purpose |
| -------- | ------- |
| Delta Outpost | Starting area and introductory quests |
| Warden's Station | Investigation and defensive equipment |
| Church Ruins | Local mythology and unsettling discoveries |
| Old Plantation | Exploration, secrets and local history |
| Cypress Town | Main community with multiple NPCs |
| Fishery | Fishing-related quests and weapon rewards |
| Sawmill | Scrap, machinery and engine upgrades |
| North Docks | Smugglers and abandoned cargo |
| Logging Camp | Missing workers and forest exploration |
| Old Lighthouse | Navigation equipment and creature observations |
| Research Facility | Major story revelations |
| Marsh Laboratory | Dangerous experiments and final story objectives |
| Abandoned Mine | Underground exploration and a critical quest item |

Every major point of interest must contain meaningful gameplay and at least one NPC quest giver.
Locations may contain additional NPCs, optional quests, hidden scrap, environmental storytelling and secrets.
Avoid empty decorative locations.

***

## 6\. Player

The game uses a first-person perspective.
The player must be able to move freely both on land and aboard the boat.

### Player Movement

* Walking
* Running
* Crouching
* Jumping
* Swimming
* Interacting with objects
* Entering and exiting buildings
* Climbing appropriate ladders
* Boarding and disembarking the boat

Swimming should be possible but dangerous.
Remaining in deep water for too long exposes the player to the creature.

### Interaction

The player can:

* Talk to NPCs
* Collect metal scrap
* Collect quest items
* Read notes
* Open doors
* Operate machinery
* Interact with switches
* Control the boat
* Operate mounted weapons
* Install upgrades
* Inspect maps

Interactions should be intuitive and consistent.

***

## 7\. The Boat

The player's boat is the central gameplay feature.
It serves as transportation, a mobile sanctuary, an upgradeable combat platform and a familiar home throughout the adventure.
The player starts with an old, poorly maintained industrial riverboat.
It gradually becomes a heavily armed monster-hunting vessel.

### Physical Boat Interior

The boat must be an actual walkable 3D environment.
The player must be able to:

* Walk around the deck.
* Enter the wheelhouse.
* Operate the steering controls.
* Walk to the mounted weapon.
* Operate the mounted weapon.
* Access the upgrade station.
* Walk around while the boat is moving.
* Leave the boat at appropriate locations.

The player must move naturally with the boat's movement without sliding, falling through the deck or being left behind.
Do not implement the boat merely as a vehicle camera with a decorative model.

### Boat Layout

* Enclosed wheelhouse
* Steering wheel and throttle
* Engine compartment
* Rear or central weapon platform
* Upgrade workbench
* Small storage area
* Exterior walkable deck
* Navigation lights
* Headlights or searchlights

### Boat Controls

Simple arcade-style navigation:

* Forward
* Reverse
* Steering
* Throttle adjustment
* Brake or neutral
* Horn
* Lights

The throttle remains at its selected setting when the player leaves the controls.
This allows the player to move to the weapon station during a pursuit without immediately stopping the boat.
The player must balance navigation and combat.

***

## 8\. Metal Scrap

Metal scrap is the primary resource and currency.
It is used for repairing and upgrading the boat.
Scrap can be discovered:

* Inside abandoned buildings
* Around industrial machinery
* Near docks
* Inside wrecked boats
* In hidden containers
* Throughout exploration areas
* As quest rewards

Scrap should be represented by recognizable physical objects in the environment.
Collecting scrap should feel satisfying and rewarding.
Metal scrap is the only general-purpose upgrade resource.
Do not introduce unnecessary crafting ingredients, hunger, thirst or complex inventories.

***

## 9\. Boat Progression

The boat has three primary upgrade categories.

| Category | Effect |
| -------- | ------ |
| Speed | Increases maximum speed and acceleration |
| Armor | Reduces damage received |
| Weapon systems | Improves combat effectiveness |

Each category has approximately ten upgrade levels.
Upgrades cost increasing amounts of metal scrap.
Higher-level upgrades may require blueprints obtained through quests.

### Visual Progression

Upgrades should visibly transform the boat.
Examples include:

* Additional armor plates
* Reinforced windows
* Larger exhaust pipes
* Improved engine components
* Additional headlights
* Reinforced railings
* Improved weapon mounts
* Protective barriers

The final boat should look substantially different from the starting vessel.
The player should feel proud of the machine they have built.

### Repairs

The boat can be repaired using metal scrap.
Repairs are performed through the onboard upgrade station.
No complicated mechanical repair minigames are necessary.

***

## 10\. Weapons

Weapons are mounted on the boat and manually operated by the player.
The starting weapon is an old, unreliable mounted machine gun.
Additional weapons are unlocked through NPC quests and discovered blueprints.

| Weapon | Characteristics |
| ------ | --------------- |
| Rustbucket | Basic machine gun with moderate damage |
| Betty | Heavy machine gun with high damage and slow cooling |
| Swamp Poker | Heavy harpoon launcher with powerful impact |
| Grandma's Breath | Short-range flamethrower |
| The Shocker | Electrical weapon that temporarily slows the creature |
| The Negotiator | Powerful experimental heavy weapon |

Weapons should have distinct strengths, weaknesses, sounds, recoil and visual effects.
Use heat buildup and cooldown mechanics rather than complicated ammunition logistics.
The player must choose which weapon to equip based on preference and anticipated encounters.
Weapons and upgrades are important quest rewards.
Do not provide the player with a handheld arsenal that makes the boat irrelevant.

***

## 11\. Main Creature

### THE MIREMAW

The local inhabitants have given the creature numerous names, but it is most commonly known as the Miremaw.
It is an enormous amphibious monstrosity resembling a grotesque combination of a prehistoric salamander, crocodile, catfish and an unknown parasitic organism.

### Appearance

* Enormous elongated body
* Unnaturally wide mouth
* Multiple rows of irregular teeth
* Long, muscular limbs
* Pale, distorted eyes
* Scarred and diseased skin
* Dark organic growths
* Long tail
* Strange protrusions along its spine

The creature must be genuinely frightening.
Unlike human NPCs, the Miremaw should not use cute Chibi proportions.
Its design should contrast strongly with the stylized human characters.

### Behavior

The Miremaw exists persistently within the world.
It can:

* Swim beneath the water.
* Move through shallow swamps.
* Travel across land.
* Detect the player.
* Investigate boat noises.
* Pursue the boat.
* Attack from multiple directions.
* Emerge unexpectedly.
* Damage the boat.
* Retreat when sufficiently injured.
* Return during later encounters.

The creature is not permanently killable during ordinary encounters.
The player must complete the main storyline to unlock the final confrontation.

### Encounter Design

Encounters should alternate between anticipation, sudden attacks, intense combat and periods of relief.
Possible warning signs include:

* Unnatural ripples
* Floating debris
* Distant roars
* Birds fleeing
* Sudden silence
* Movement between trees
* Large silhouettes beneath the surface
* Strange noises beneath the boat

The player should never feel entirely safe outside established settlements.
However, encounters must not be so frequent that exploration becomes frustrating.

***

## 12\. NPCs

All human characters should be generated using the Chibi style from BadCharacters.
NPCs should have distinctive silhouettes, clothing, accessories, personalities and animations.
The contrast between expressive little characters and the horrific environment is intentional.
NPCs must be memorable, strange and entertaining.

### NPC Requirements

* Idle animations
* Talking animations
* Appropriate gestures
* Facial expressions where supported
* Unique appearance
* Distinct personality
* Dialogue interactions
* Quest availability indicators
* Persistent quest states
* Updated dialogue after quest completion

NPCs remain at their appropriate locations or follow simple local routines.
A complicated social simulation is not necessary.

***

## 13\. Main Characters

### Earl Boggins

**Location:** Delta Outpost
**Role:** Introduces the player to the boat and the region.
An elderly mechanic who sold his previous boat to someone who disappeared.
**Dialogue:**

> "She's a good boat. Mostly waterproof. Which, around here, is considered a premium feature."

> "If something bites the boat, shoot it. If something bites you, I recommend screaming. That's about the extent of my medical training."

### Sheriff Dwayne Pickett

**Location:** Warden's Station
**Role:** Introduces the creature and rewards armor blueprints.
A self-appointed law enforcement officer who has not received a salary in eleven years.
**Dialogue:**

> "Officially, there ain't no monster. Unofficially, it's eaten three deputies and my barbecue."

> "I'd arrest it, but the paperwork would be ridiculous."

### Sister Agnes

**Location:** Church Ruins
**Role:** Explains local folklore and provides important story information.
An intimidating elderly nun who appears completely unafraid of the creature.
**Dialogue:**

> "The Lord works in mysterious ways. That thing works in considerably less mysterious ways. Mostly biting."

### Walter "Two Fingers" McGraw

**Location:** Sawmill
**Role:** Provides engine upgrade blueprints.
A cheerful engineer with an unfortunate history involving industrial machinery.
**Dialogue:**

> "People ask why they call me Two Fingers. That's between me and the Occupational Safety Administration."

> "More horsepower? Sure. The engine might explode, but it'll explode much faster."

### Delilah Crowe

**Location:** Fishery
**Role:** Unlocks the harpoon weapon.
An exceptionally competitive fisherwoman who refuses to acknowledge the Miremaw as anything other than a personal fishing challenge.
**Dialogue:**

> "Monster? That's a fish. And I'll thank you not to exaggerate the size of my competition."

> "I hooked it once. Lost the rod, the boat, and most of my enthusiasm."

### Milton Graves

**Location:** Old Plantation
**Role:** Reveals the history of the region.
A paranoid historian who believes every local disaster is connected.
Occasionally, he is correct.
**Dialogue:**

> "They said I was crazy. Then the swamp ate their house. Nobody's apologized."

### Vernon and Clyde

**Location:** North Docks
**Role:** Unlock the heavy machine gun.
Two incompetent smugglers constantly blaming each other for missing cargo.
**Dialogue:**

> Vernon: "Clyde lost the shipment."
> Clyde: "The shipment was eaten."
> Vernon: "That's a kind of losing."

### Dr. Penelope Finch

**Location:** Research Facility
**Role:** Explains the creature's origin.
A scientist desperately trying to describe an obvious disaster using harmless scientific terminology.
**Dialogue:**

> "We prefer the term unexpected biological enlargement."

> "Technically, the experiment was successful. The containment building was considerably less successful."

### Old Man Lenny

**Location:** Old Lighthouse
**Role:** Provides navigation-related quests and creature sightings.
A retired lighthouse keeper who claims to understand what the monster is thinking.
**Dialogue:**

> "It don't like Tuesdays."

> "Why?"

> "Neither do I. We understand each other."

### Buck Hensley

**Location:** Logging Camp
**Role:** Provides missing-worker investigations and scrap rewards.
A lumberjack who has started assigning names to every suspicious noise in the forest.
**Dialogue:**

> "That one was Gerald. Gerald's probably a tree."

> "The screaming one? That's definitely not Gerald."

### Mabel Rook

**Location:** Cypress Town
**Role:** Provides local quests and connects several character storylines.
A practical shopkeeper who continues operating despite the collapse of the local economy.
**Dialogue:**

> "We accept cash, scrap, and apologies. Mostly scrap."

> "Don't feed the monster. We're trying to discourage repeat customers."

***

## 14\. Quest Design

Quests are the primary method of delivering story, progression and exploration objectives.
Every major NPC should provide at least one substantial quest.
Quests should involve traveling through the world, exploring locations, retrieving items, solving simple environmental problems and discovering the region's history.

### Quest Examples

| Quest | Objective | Reward |
| ----- | --------- | ------ |
| Mostly Waterproof | Retrieve Earl's missing toolbox | Boat upgrade access |
| Law and Disorder | Recover the sheriff's abandoned equipment | Armor blueprint |
| Holy Mackerel | Investigate strange objects beneath the church | Story discovery |
| Industrial Strength | Recover engine parts from the sawmill | Engine blueprint |
| Gone Fishing | Retrieve Delilah's experimental harpoon | Harpoon weapon |
| Definitely Not Haunted | Investigate the plantation basement | Story item |
| Missing Shipment | Locate the smugglers' abandoned cargo | Heavy machine gun |
| Timber! | Investigate the missing logging crew | Metal scrap |
| Light at the End | Restore the lighthouse | Searchlight blueprint |
| Scientific Misconduct | Recover research documents | Main story progression |
| A Shocking Development | Recover an experimental generator | Electrical weapon |
| The Negotiator | Recover and assemble experimental weapon components | Final heavy weapon |

### Quest Rewards

* Metal scrap
* Weapon unlocks
* Upgrade blueprints
* Story information
* Access to previously locked locations
* Important quest items
* Optional cosmetic boat decorations

Rewards should be meaningful.
A quest should contribute to character development, world exploration, mechanical progression or the main story.
Avoid excessive generic fetch quests without narrative context.

***

## 15\. Dialogue System

Dialogue is a major part of Blackwater's identity.
NPC conversations should be humorous, eccentric and occasionally unsettling.
Humor should come from personalities, absurd circumstances and the inhabitants' familiarity with the region's horrors.
Do not turn every frightening encounter into a joke.

### Dialogue Features

* First-person conversations
* NPC gestures
* Character name display
* Readable subtitles
* Optional dialogue choices
* Quest acceptance
* Quest completion dialogue
* Additional conversations after story milestones
* Optional voice acting support
* Ability to skip dialogue

Dialogue should be concise and characterful.
Avoid long exposition dumps.
Important information should be delivered naturally through conversations, documents and environmental discoveries.

***

## 16\. Main Story

### Act I: Welcome to Blackwater

The player arrives at Delta Outpost after receiving a mysterious request for help.
Earl provides the player with a damaged riverboat.
The player learns basic navigation, scrap collection, NPC interaction and weapon operation.
The first encounter with the Miremaw establishes the central threat.

### Act II: The Locals

The player travels throughout the region, helping inhabitants and investigating disappearances.
Different NPCs provide contradictory explanations for the creature.
The player acquires new weapons, blueprints and equipment.
Gradually, the player discovers a connection between the monster and an abandoned research facility.

### Act III: Beneath the Surface

Research documents reveal that experiments involving a previously unknown swamp organism caused uncontrolled biological growth.
The creature escaped containment and established a network of biological growths throughout the region.
Three experimental resonance cores, originally used to influence the organism, remain scattered across dangerous locations.
The player must recover them.

### Act IV: The Hunt

The player discovers how to activate the cores and lure the creature into an area where it can be permanently destroyed.
The player is encouraged to finish optional quests and upgrade the boat before activating the equipment.

### Act V: Final Confrontation

The player activates the resonance equipment at the Marsh Laboratory.
The Miremaw emerges in its most aggressive form.
A prolonged final encounter takes place through the surrounding waterways.
The battle includes multiple attack patterns and opportunities to use the acquired weapons.
The player must survive, fight back and ultimately destroy the creature.
Following the battle, the player can return to surviving NPCs and receive unique concluding dialogue.
The world remains explorable after the ending.

***

## 17\. Horror Direction

BLACKWATER should be genuinely atmospheric and frightening despite its humorous NPCs.

### Environmental Horror

* Thick volumetric fog
* Dark forests
* Partially submerged buildings
* Abandoned interiors
* Strange organic growths
* Disturbing environmental evidence
* Flickering industrial lights
* Limited visibility
* Unexplained distant movement
* Sudden environmental silence

### Audio Horror

Sound design is extremely important.
Include:

* Water splashing against the boat
* Creaking wooden docks
* Diesel engine noises
* Distant thunder
* Insects and frogs
* Birds suddenly becoming silent
* Unidentifiable underwater sounds
* Creature vocalizations
* Heavy movement in the forest
* Scraping beneath the hull

Music should be relatively sparse during exploration.
Creature encounters may introduce intense, disturbing musical elements.
The player should sometimes mistake ordinary environmental noises for the creature.

### Horror Balance

NPC locations provide temporary emotional relief.
Travel between locations restores tension.
The humor makes players comfortable.
The environment makes them uncomfortable again.

***

## 18\. Art Direction

Combine stylized, low-poly assets with high-quality modern lighting and atmospheric rendering.

### Characters

* BadCharacters Chibi style
* Expressive proportions
* Distinctive clothing
* Slightly exaggerated animations
* Memorable silhouettes

### Environment

* Stylized geometry
* Detailed atmospheric composition
* Muted greens and browns
* Dark water
* Rusty industrial equipment
* Weathered wood
* Warm amber lights
* Deep shadows
* Dense vegetation

### Creature

* Grotesque organic design
* Unnatural proportions
* Disturbing movements
* Strong recognizable silhouette
* More threatening appearance than human characters

### Forward+ Rendering Features

* Volumetric fog
* Dynamic shadows
* Reflective water
* Screen-space effects where appropriate
* Emissive lighting
* Atmospheric particles
* Dynamic weather
* Day and night cycle
* Water wakes and foam

The game should not look like a bright children's game simply because its characters are Chibi.
The environment and lighting must communicate serious horror.

***

## 19\. Water Rendering

Investigate and reuse suitable water rendering technology from The River repository.
The swamp water should feature:

* Dark, murky colors
* Reflections
* Ripples
* Surface distortion
* Depth-dependent coloration
* Moving foam
* Boat wakes
* Creature disturbances
* Rain interaction where practical
* Floating debris

Waterways must be physically navigable.
The player, boat and creature must interact correctly with the water surface.
Prioritize atmospheric appearance and reliable gameplay over expensive fluid simulations.

***

## 20\. User Interface

The interface should be minimal, readable and thematic.

### HUD

* Player health
* Boat health
* Metal scrap count
* Equipped weapon
* Weapon heat
* Current interaction prompt
* Optional quest tracking

### World Map

The player can open a detailed illustrated map showing:

* Current position
* Waterways
* Discovered docks
* Known locations
* Quest markers
* Completed quests
* Major objectives

The creature's exact location should not normally appear on the map.

### Boat Upgrade Interface

Display:

* Current upgrade levels
* Available blueprints
* Scrap balance
* Upgrade costs
* Repair options
* Unlocked weapons
* Currently equipped weapon

***

## 21\. Save System

Implement reliable save and load functionality.
Save:

* Player position
* Boat position and orientation
* Boat health
* Player health
* Metal scrap
* Collected items
* Unlocked blueprints
* Upgrade levels
* Unlocked weapons
* Quest states
* NPC dialogue progression
* Discovered locations
* Main story progression
* Creature state

Include manual saves and automatic saves at appropriate moments.
Prevent saves from placing the player into unavoidable death situations.

***

## 22\. Technical Requirements

* Godot with C# scripting.
* Forward+ rendering.
* First-person player controller.
* Functional walkable moving boat.
* Arcade-style boat navigation.
* Mounted weapon combat.
* Persistent creature AI.
* Handcrafted open world.
* Physical scrap pickups.
* Data-driven quest definitions.
* Reusable NPC dialogue system.
* Boat upgrade system.
* Blueprint unlock system.
* Functional save and load.
* Appropriate navigation for land and water creatures.
* Optimized vegetation and environmental rendering.

Keep Blackwater self-contained.
External repositories are asset and technology sources, not projects to be modified.

***

## 23\. Features Outside the Intended Scope

Do not unnecessarily expand the project with:

* Hunger and thirst
* Base building
* Farming
* Detailed crafting
* Complex fuel logistics
* Realistic engine maintenance
* Inventory management simulators
* Procedurally infinite worlds
* Multiplayer
* Complicated faction simulations

These systems would distract from the intended gameplay loop.
Blackwater is an action-horror adventure, not a survival simulator.

***

## 24\. Development Instructions for AntiGravity

Develop BLACKWATER as a cohesive, playable game.
Do not limit development to an isolated test scene, benchmark, visual prototype or preliminary technology demonstration.
Use the supplied world map as the geographical design reference.
Build the interconnected gameplay systems required for the complete adventure, including exploration, NPC conversations, quests, boat navigation, weapon combat, scrap collection, blueprints, upgrades, creature encounters and story progression.
Use BadCharacters to generate distinctive Chibi NPCs without modifying its repository.
Investigate The River repository for suitable water rendering technology without modifying the original project.
Use original characters, dialogue, creature designs, environments, story and visual assets.
Maintain the accessible, rewarding gameplay structure established by Choo-Choo Charles while giving BLACKWATER its own identity.
The final experience should be entertaining, frightening, occasionally ridiculous and satisfying to complete.

***

**BLACKWATER**
*Something in the water is hungry.*
*The locals recommend not thinking about it.*
