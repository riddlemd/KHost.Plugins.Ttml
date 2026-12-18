# Test fixtures

Every file here may be committed: each is either written for these tests or carries a licence compatible with this
repository's MIT licence. Lyrics from the AMLL TTML database (copyrighted song words) are never copied in; their
structure is reproduced in hand-made files with public-domain words instead.

| File | What it is | Source | Licence |
|---|---|---|---|
| `absolute-times-no-marker.ttml` | The shape of an AMLL database file without `itunes:timing`: absolute times on `div`, `p` and `span`, a `div` in no namespace, two agents, `itunes:key` | Hand-made for these tests; words from *The Star* (Jane Taylor, 1806) | Public domain words; file MIT (this repository) |
| `relative-times.ttml` | Plain W3C TTML with times relative to the parent's begin, as the specification has them | Hand-made for these tests; same words | Public domain words; file MIT (this repository) |
| `duet-overlap-background.ttml` | The shape of an Apple Music / AMLL duet (`itunes:timing="Word"`, absolute times): two agents whose lines overlap, a line with `x-bg` background vocals running past its lead words, an `x-translation` | Hand-made for these tests; words from *Row, Row, Row Your Boat* (1852) | Public domain words; file MIT (this repository) |
| `w3c-ttml1-prstn-break.ttml` | W3C TTML1 presentation test: a `br` in a line-timed `p` | [w3c/ttml1-tests `presentation/valid/ttml1-prstn-break.xml`](https://github.com/w3c/ttml1-tests/blob/main/presentation/valid/ttml1-prstn-break.xml), unchanged but for the extension | W3C 3-clause BSD License (below) |
| `w3c-ttml1-prstn-animation.ttml` | W3C TTML1 presentation test: a `seq` `div`, a `p` with only a `dur`, a `set` animation inside it | [w3c/ttml1-tests `presentation/valid/ttml1-prstn-animation.xml`](https://github.com/w3c/ttml1-tests/blob/main/presentation/valid/ttml1-prstn-animation.xml), unchanged but for the extension | W3C 3-clause BSD License (below) |

Not copied: the W3C tests `ttml1-prstn-anonymous-span-duration-implicit` and `ttml1-prstn-span-duration-implicit`
expect text with no time of its own inside a `seq` container to have no duration and not be shown; this plugin shows it
across its line, so they would only pin a known difference from the specification. The Navidrome fixtures are GPL and
are not copied either.

## W3C 3-clause BSD License

The W3C test files are Copyright © World Wide Web Consortium (MIT, ERCIM, Keio, Beihang) and others, from the
[W3C TTML1 test suite](https://github.com/w3c/ttml1-tests), which its contributors license under both the W3C Test
Suite License and the [W3C 3-clause BSD License](https://www.w3.org/copyright/3-clause-bsd-license-2008/); they are
used here under the latter:

> Redistribution and use in source and binary forms, with or without modification, are permitted provided that the
> following conditions are met:
>
> - Redistributions of works must retain the original copyright notice, this list of conditions and the following
>   disclaimer.
> - Redistributions in binary form must reproduce the original copyright notice, this list of conditions and the
>   following disclaimer in the documentation and/or other materials provided with the distribution.
> - Neither the name of W3C nor the names of its contributors may be used to endorse or promote products derived from
>   this work without specific prior written permission.
>
> THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES,
> INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
> DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
> SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
> SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY,
> WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
> OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
