# BLACKWATER: casting sheet

13 voices, 211 lines. Every voice id below matches NoorVox's profile rule `^[a-z][a-z0-9_]{1,39}$`, and
`voices design --name bw_earl …` produces exactly the id `bw_earl`, so `make_voices.ps1` works without edits.
If you name a voice differently, change the `$Cast` table at the top of `make_voices.ps1`.

**How to make one** (each run invents a *new* voice; keep the `seed` from the JSON if you like it, and pass `--seed` to remake it):

```powershell
$nv = "E:\Apps\NoorVox\noorvox.exe"
& $nv voices design --name bw_earl --language english --json --quiet `
  --description "<paste the description>" --text "<paste an audition line>"
```

Designed voices copy the **mood of their sample**, so use an audition line that sounds like the character's usual delivery.
They're spoken by **qwen3-tts-1.7b-base** (default in `make_voices.ps1`) or Chatterbox (`chatterbox-english`, `chatterbox-turbo`).
The Voice lab in the studio works too: any designed/saved voice with the id below is fine.

Accent palette: lots of South, deliberately not the same South. Louisiana Cajun, New Orleans, East Texas, Mississippi backwoods,
Appalachian, Gulf Coast, faded Southern gentry, plus one out-of-towner (Finch) and an old-radio narrator.

---

## Earl Boggins: `bw_earl`

- **Where:** Delta Outpost (`delta_outpost`). **Lines:** 19
- **Who:** Old boat mechanic who sends you the letter, gives you the boat, and plays down every danger. Kind, tired, funny without trying.
- **Description:**
  > An elderly man in his seventies from rural south Louisiana, a boat mechanic. Warm, gravelly, slightly rasping voice with a relaxed bayou drawl. Speaks at an unhurried pace with dry, understated humour, like he is telling you something obvious over a workbench.
- **Audition:**
  - "She's a good boat. Mostly waterproof. Which, around here, is considered a premium feature."
  - "If something bites the boat, shoot it. If something bites you, I recommend screaming."

## Sheriff Dwayne Pickett: `bw_pickett`

- **Where:** Warden's Station (`wardens_station`). **Lines:** 17
- **Who:** Self-appointed sheriff, unpaid for eleven years, no handcuffs, all paperwork. Tries for authority, lands on weary.
- **Description:**
  > A middle-aged man in his fifties, a small-town sheriff from East Texas. Medium-low, slightly nasal voice with a broad, flat Texas drawl. Speaks with tired, official-sounding authority and completely deadpan delivery, pausing before the punchline.
- **Audition:**
  - "Officially, there ain't no monster. Unofficially, it's eaten three deputies and my barbecue."
  - "I'd arrest that thing, you know. But the paperwork would be ridiculous."

## Sister Agnes: `bw_agnes`

- **Where:** Church Ruins (`church_ruins`). **Lines:** 16
- **Who:** 78-year-old nun, completely unafraid of the creature, more frightening than it. Every joke delivered stone-faced.
- **Description:**
  > An elderly woman in her late seventies, a stern Catholic nun from old Louisiana parish country. Thin but firm, precise voice with crisp, clipped consonants and only a faint Southern lilt. Speaks slowly and with total authority, never raising her voice, never smiling.
- **Audition:**
  - "The Lord works in mysterious ways. That thing in the water works in considerably less mysterious ways. Mostly biting."
  - "You're standing on consecrated ground with muddy boots. I'll allow it. This once."

## Walter "Two Fingers" McGraw: `bw_walter`

- **Where:** Sawmill (`sawmill`). **Lines:** 19
- **Who:** Cheerful engineer with a long and unfortunate history with industrial machinery. Upbeat about things that should not be upbeat.
- **Description:**
  > A man in his late forties, a sawmill engineer from the Appalachian foothills. Bright, reedy, energetic voice with a quick country twang. Speaks fast and cheerfully, grinning through every sentence, especially when describing accidents.
- **Audition:**
  - "People ask why they call me Two Fingers. That's between me and the Occupational Safety Administration."
  - "More horsepower? Sure. The engine might explode, but it'll explode much faster."

## Delilah Crowe: `bw_delilah`

- **Where:** Fishery (`fishery`). **Lines:** 14
- **Who:** Ferociously competitive fisherwoman. The Miremaw is not a monster; it's a fish, and it's *her* fish.
- **Description:**
  > A woman in her forties, a tough fisherwoman from the Mississippi Gulf Coast. Strong, slightly husky voice with a confident coastal drawl. Speaks brashly and proudly, quick to scoff, with a competitive edge and a hint of wounded pride.
- **Audition:**
  - "Monster? That's a fish. And I'll thank you not to exaggerate the size of my competition."
  - "I hooked it once. Lost the rod, the boat, and most of my enthusiasm."

## Milton Graves: `bw_milton`

- **Where:** Old Plantation (`plantation`). **Lines:** 15
- **Who:** Paranoid amateur historian. Everything is connected. Occasionally he is right, and insufferable about it.
- **Description:**
  > A thin, nervous man in his sixties, an amateur historian from old Georgia-Carolina Southern gentry. Educated, slightly high, breathy voice with a soft, genteel Southern accent. Speaks quickly in hushed, conspiratorial bursts, glancing over his shoulder, then suddenly indignant.
- **Audition:**
  - "They said I was crazy. Then the swamp ate their house. Nobody's apologised."
  - "Coincidences are just conspiracies that haven't been caught yet."

## Vernon: `bw_vernon`

- **Where:** North Docks (`north_docks`). **Lines:** 12 (plus Clyde's 8 in the same conversations)
- **Who:** The brains of a two-man smuggling operation, which is not saying much. Fast-talking, defensive, permanently exasperated with Clyde.
- **Description:**
  > A wiry man in his thirties, a small-time smuggler from Cajun Louisiana. Quick, sharp, slightly raspy tenor with a thick Cajun accent. Speaks fast and defensively, like he is always talking his way out of trouble, with exasperated sighs.
- **Audition:**
  - "Whoa, whoa. We ain't doing nothing. We're just two honest businessmen, standing on a dock, being honest."
  - "Clyde says the monster's a myth. Clyde also says the moon is a lamp."

## Clyde: `bw_clyde`

- **Where:** North Docks (`north_docks`). **Lines:** 8 (always inside Vernon's conversations; ids start with `vernon_`)
- **Who:** Vernon's partner. Slow, sincere, not bright, accidentally honest. Must sound clearly different from Vernon next to him.
- **Description:**
  > A big, slow man in his thirties from Cajun Louisiana. Deep, soft, rounded voice with a lazy drawl. Speaks slowly and earnestly, a little puzzled, completely sincere, with long gaps between words.
- **Audition:**
  - "The shipment was eaten."
  - "Here's Betty. She's loud. She's hot. Treat her nice."

## Dr. Penelope Finch: `bw_finch`

- **Where:** Research Facility (`research`). **Lines:** 31 (the biggest part)
- **Who:** The scientist who made the monster, explaining it in the gentlest possible jargon. Flustered, guilty, brilliant, over-caffeinated.
- **Description:**
  > A woman in her late thirties, a research scientist from the American Northeast, clearly not from the South. Clear, bright, educated voice. Speaks rapidly and nervously, over-precise and euphemistic, tripping over her own corrections with an anxious little laugh.
- **Audition:**
  - "We prefer the term unexpected biological enlargement."
  - "Technically, the experiment was successful. The containment building was considerably less successful."

## Old Man Lenny: `bw_lenny`

- **Where:** Old Lighthouse (`lighthouse`). **Lines:** 15
- **Who:** Retired lighthouse keeper who claims to understand what the monster is thinking. Gentle, odd, peaceful, slightly unsettling.
- **Description:**
  > A very old man in his eighties, a retired lighthouse keeper from coastal Louisiana. Thin, creaky, airy voice with an old Cajun lilt. Speaks very slowly and dreamily, with long pauses, calm and oddly serene, as if half listening to something far away.
- **Audition:**
  - "It don't like Tuesdays."
  - "When it goes quiet. When the frogs stop. That's when it's close. Listen for the quiet."

## Buck Hensley: `bw_buck`

- **Where:** Logging Camp (`logging_camp`). **Lines:** 15
- **Who:** Lumberjack foreman whose crew is gone. He names every noise in the forest. Big man, spooked, coping with jokes.
- **Description:**
  > A big, broad man in his forties, a lumberjack foreman from the backwoods of Mississippi. Deep, low, chesty bass voice with a slow rural drawl. Speaks quietly and warily, half whispering, as if something in the trees is listening.
- **Audition:**
  - "Shh. Listen. Hear that? That one was Gerald. Gerald's probably a tree."
  - "The screaming one? That's definitely not Gerald."

## Mabel Rook: `bw_mabel`

- **Where:** Cypress Town (`cypress_town`). **Lines:** 15
- **Who:** Shopkeeper who runs the store, the post office, the bank and the town. Practical, sardonic, calls you "dear".
- **Description:**
  > A woman in her sixties, a shopkeeper from a small town outside New Orleans. Warm, brisk, slightly smoky alto with a Yat-tinged New Orleans accent. Speaks efficiently and sardonically, like she has three other customers waiting, but with real warmth underneath.
- **Audition:**
  - "We accept cash, scrap, and apologies. Mostly scrap."
  - "Don't feed the monster. We're trying to discourage repeat customers."

## Narrator: `bw_narrator`

- **Where:** narration set. **Lines:** 15 (the opening letter `letter_1`…`letter_5`, and the 10 notes `note_*`, read as "Title. Text")
- **Who:** Reads the letter and the notes found around the county. An old-time radio storyteller: dry, deadpan, enjoying the joke quietly.
- **Description:**
  > A mature man in his sixties with a classic mid-century American radio announcer voice. Smooth, resonant, warm baritone with a faint Southern softness. Speaks in a measured, deliberate pace with perfectly dry, deadpan timing, as if reading a ghost story on late-night radio.
- **Audition:**
  - "Come to Delta Outpost. Ask for Earl. Do not swim. Regards, E. Boggins. P.S. Seriously. Do not swim."
  - "Safety sign. THIS MILL HAS GONE [ 0 ] DAYS WITHOUT AN ACCIDENT. The zero has been painted on. Permanently."

---

### Lines worth a listen

- `note_sawmill` contains `[ 0 ]`; `note_warden` contains `($4.11)`; `note_delta` has times like `4:12`. If they come out oddly, add pronunciation
  rules (`noorvox pronunciation set --project voice\project --match "[ 0 ]" --replace zero --partial`) instead of editing the text,
  so the subtitles stay as written. On Chatterbox Turbo, square brackets are its tag syntax, so check that line in particular.
- All-caps words in notes (`CANCELLED`, `WANTED`, `NOT`) may get shouted. That might be a feature.
