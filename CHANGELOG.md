# Changelog

## 0.5.2 (beta)
- The music library notes when a custom song doesn't chart every difficulty, e.g. "Expert only (others auto-generated)", in the spot next to the genre. (Turn off with `ShowChartedDifficulties`.)

## 0.5.1 (beta)
- Charts that only have some difficulties (often Expert-only) now get the missing ones generated from the nearest difficulty, thinned out for Medium and Easy. Previously, picking a missing difficulty showed an empty highway. (Turn off with `GenerateMissingDifficulties`.)
- Menu previews no longer premix stems for every song you scroll past, only the one you stop on.

## 0.5.0 (beta), first public release
- Clone Hero songs (`.mid` / `.chart`) in the music library: guitar, groove, drums (incl. 5-lane to 4-lane pro) and vocals.
- All stems through the game's mixer; split stems premixed at load.
- Previews, album art, length and BPM in the music library.
- "Custom Songs" genre filter.
- Background scanning with a chart cache and an on-screen loading counter.
- Spelling normalization for genre, artist and album (fixes crashes with large libraries).
- Generated drummer animations and singer lip sync.
- F8 menu: refresh song list, mute miss sounds, toggles.
- Score uploads blocked for custom songs.
