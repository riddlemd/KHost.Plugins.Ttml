# Test fixtures

Every file here may be committed: each is either written for these tests or carries a licence compatible with this
repository's MIT licence. Lyrics from the AMLL TTML database (copyrighted song words) are never copied in; their
structure is reproduced in hand-made files with public-domain words instead.

| File | What it is | Source | Licence |
|---|---|---|---|
| `absolute-times-no-marker.ttml` | The shape of an AMLL database file without `itunes:timing`: absolute times on `div`, `p` and `span`, a `div` in no namespace, two agents, `itunes:key` | Hand-made for these tests; words from *The Star* (Jane Taylor, 1806) | Public domain words; file MIT (this repository) |
| `relative-times.ttml` | Plain W3C TTML with times relative to the parent's begin, as the specification has them | Hand-made for these tests; same words | Public domain words; file MIT (this repository) |
| `duet-overlap-background.ttml` | The shape of an Apple Music / AMLL duet (`itunes:timing="Word"`, absolute times): two agents whose lines overlap, a line with `x-bg` background vocals running past its lead words, an `x-translation` | Hand-made for these tests; words from *Row, Row, Row Your Boat* (1852) | Public domain words; file MIT (this repository) |
