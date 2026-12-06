# The Blackwater Bugle (BLACKWATER dev log)

This is the public dev log for BLACKWATER. It's written as the county's own soggy local
newspaper, **The Blackwater Bugle** ("est. whenever, still damp"), and it reports on the
studio's work as if it were local news.

Plain static site: `index.html` + `style.css` + `images/`. No build step.
`.gdignore` keeps Godot from importing anything in here.

Publishing: `.github/workflows/devlog.yml` deploys this folder to GitHub Pages whenever a
push to `main` touches `devlog/**`. You can also run it by hand (Actions → Dev log → Run
workflow). One-time setup: repo Settings → Pages → Source = **GitHub Actions**.

To preview locally, just open `index.html` in a browser.

## Voice rules (Tom's brief)

> "A nice designed atmospheric dev log with nice layout and interesting look. But as usual
> no technical mumbo-jumbo. Something fun to read."

- **No technical talk at all.** No engines, shaders, code, physics, frame rates, file
  formats, tools or pipelines. If a reader couldn't see or hear it while standing in the
  swamp, it doesn't go in.
- Describe what a **visitor to Blackwater County would notice**: the fog, the lamps, the
  boat, the locals, the noises, the thing in the water.
- Warm, funny, slightly spooky. The locals are ridiculous; the swamp is not.
- **Only true things.** Report what actually exists in the game right now. Jokes and
  in-world framing are fine ("LOST: one barbecue"), invented features or events are not.
- Quote the locals sparingly (a handful per issue, from `data/npcs.json`), so the game
  still has surprises left.
- Making-of colour is welcome if it's human, not technical (who took the photos, what
  Noor is lobbying for this week).

## Newspaper style

- Each issue has a dateline: `Issue No. N · Weekday, D Month YYYY`.
- Headlines in local-news voice ("Local Mechanic Lends Riverboat; Calls It 'Mostly
  Waterproof'"), a kicker above, an italic deck below.
- Recurring furniture: the weather ear ("Fog. More fog. Possibly teeth."), Monster
  Sightings Tally, Sheriff's Notices, Classifieds, From the Editor's Desk.
- Photos are taped polaroid "plates" with handwritten captions. Captions describe what's
  actually in the picture, with a joke if one fits.

## Adding a new issue

1. Copy the current `index.html` to `issue-01.html` (archive), then edit `index.html`
   for the new issue. Bump the issue number and date, and add a link to the archive in the
   footer.
2. Reuse the existing building blocks (all styled in `style.css`):
   - story section: `<section class="story">` with `.story__head` (`.kicker`, `.headline`,
     `.deck`) and body text in `<div class="cols">`; first paragraph gets `class="dropcap"`
   - photo: `<figure class="plate tilt-l">` (or `tilt-r`, `tilt-l2`, `tilt-r2`) with an
     `<a>` to the full image, an `<img>` with real `alt` text, and a `<figcaption>`
   - boxes: `<div class="box">` with `<h3 class="box__title">`
   - quotes: `<blockquote class="pull">` with `<cite>`
   - separators: `<hr class="rule">` / `<hr class="rule rule--double">`
3. Check it at desktop width and at phone width (~375px).

## Images

- Put them in `images/`, **JPG, about 1600px wide**, sensible quality (~100–200 KB each).
- Lowercase, underscores: `boat_dock.jpg`, `miremaw.jpg`.
- Always include `width`/`height` on the `<img>` and `loading="lazy"` for anything below
  the front page.
- Only our own screenshots and art. No external images.
