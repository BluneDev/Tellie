# Cast photos on film pages

## Intent
Film pages show who is in the film with their picture and role, "like Plex". Xtream providers send names only (and not for
every film), so pictures come from TMDB with the user's own free key.

## Goals
- Round photo, actor name and role underneath, up to 12 people, on Windows, Linux and Android (TV and mobile).
- Films the provider names nobody for get a cast from TMDB when TMDB has the film.
- TMDB has its own section in Settings (the key is at present under Channels & Categories and was not found).

## Non-goals
Pressing an actor; series; biographies; storing photos or credits in the database.

## Behaviour
1. A TMDB key is set and **Cast Photos** is on (the default): find the film on TMDB with the matching already used for scores
   (title and year agree), ask for its credits and show the first 12.
2. Otherwise, or with no match, no credits, a refused key or no network within 5 seconds: the provider's names with initials,
   as today.
3. No names at all: "More like this", as today.

Nothing is drawn under the film until it is known which of the three applies, so one never flashes up before another.
A person without a picture, or whose picture fails to load, keeps their initials. Nothing to press, so no key has to reach it.
Titles that look adult are not sent to TMDB (the background lookup already keeps hidden, locked and adult ones back; the
film page also leaves locked ones alone).

## Settings
A new section **TMDB** holds: the key, Cast Photos, TMDB Ratings, Genre Categories, Trending, and the existing note with
TMDB's required wording. The switches show once a key is set. The old block under Channels & Categories goes.
Cast Photos is kept in backups like the other TMDB switches; the key stays out of backups as it is now on each platform.

## Approaches
- **TMDB (chosen):** pictures and roles for nearly every film; needs the user's key.
- Jellyfin/Emby person images only: no help with Xtream.
- Provider images: Xtream sends none.

## Left to the builder
Credits are kept in memory for the session only (no database change).
