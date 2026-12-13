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
