# Design Log — VR Rock Band

Every design decision, the alternatives I considered, why I chose what I did, and what testing showed.

---

## Help players sound good — Dec 13

**Decision:** The system should help players sound good.

**Alternatives:** Let players sound exactly as good or bad as they actually play.

**Why:** This game isn't meant to be a learning game or about how to do it right. It's mostly to have an interactive system that feels fun, like when you play air guitar or pretend to play drums.

**Open question:** If their interaction with the instruments has little or minimal effect on the sound playing, it stops feeling like they're playing. How much help is too much? This became my research question.

---

## Start with one instrument (drums) — Dec 13

**Decision:** Rebuild with drums only, then add other instruments only if time allows.

**Alternatives:** Rebuild all four instruments (drums, bass, guitar, keys) like the first version.

**Why:** It isolates for one type of sound and motion, so when I test how much help is too much, I know the results come from that one interaction and not from four different ones mixed together.

---

## Hit detection — Dec 13

**Decision:** Motion-based. A hit happens when the hand moves down fast and then suddenly stops.

**Alternatives:** Touch-based. A hit happens when the hand enters the drum's collider.

**Why:** That's how we air drum. There's nothing physical stopping your hand, so a hand passing through a collider wouldn't feel like a hit.

**Test:** Do players feel their hits land when they expect?

---

## v1 — the bare minimum — Dec 13

**Decision:** v1 is a cylinder that can be hit and produce a sound. No beat snapping, no backing band, no help.

**Why:** It makes it easier to build and isolate necessary components, such as depth of sound, before layering multiple drums and cymbals.

**Test results:** *[Add after testing: what players did and said]*

**What I'll change next:** *[Add after testing]*

## v1.1 — count hits when tracking drops — Dec 14
**Decision:** If the hand disappears mid-swing, count it as a hit.
**Why:** Fast swings blur, so the webcam loses the hand right at the hit.
**Test results:** It's a little better now.

## v2 — backing beat — Dec 14
**Decision:** A backing beat (kick + hi-hat) with a gap on beats 2 and 4 for the player's snare.
**Why:** The beat should feel as if you're actually contributing to the overall song.
Leaving a gap means giving space for the players beats.

## v3 — drum kit — Dec 15
**Decision:** Multiple drums positioned left and right, with the cymbal on the far right and higher.
**Why:** When you're hitting air drums you hit in multiple directions, and a
cymbal crash adds to the realism of a real drum set.
**Test results:** v3 works.


## v4a — keyboard — Dec 17
**Decision:** A row of 8 flat rectangular keys that can be pressed and produce
sound, one for each note of the scale. The player chooses a note by where they hit.
**Test results (v4a):** It just sounds like a normal scale.

## v4b — keys follow the chord progression — Dec 17
**Decision:** The keys change notes to match the song's current chord.
**Why:** So it feels like you are actually playing the song.

**Test results (v4b):** It's hard to tell. I can only play a single note at a
time, and I can't tell the chord or the progression.

## v4c — band plays the chords — Dec 17
**Decision:** Keep both the chord pad and the bass line.
**Test results:** I liked the combination of both the best. It doesn't feel like
it's playing for me, but more like they're playing with me.

## v4d — band plays under the drums too — Dec 17
**Why:** It feels like you're contributing to a band rather than playing an
isolated instrument, which is the goal.

**Finding (v5):** It's currently from the crowd's perspective. It would be
better from the player's perspective, looking into the crowd.