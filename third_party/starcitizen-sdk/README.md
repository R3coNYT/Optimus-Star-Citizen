# Star Citizen SDK — vendored Protobuf definitions

These files are **not Optimus**, and they are **not under the GPL**.

They come from Cloud Imperium Games' own SDK, and they keep their own licence — the Star Citizen
Developer Terms and Licence, reproduced in `LICENSE`, with `NOTICE` beside it. The project's
GPL-3.0 covers Optimus; it stops at this folder.

That separation is not bureaucratic tidiness. Section 1 of the RSI licence says in as many words:
*“Do not sublicense RSI materials or impose conflicting restrictions. Recipients take their licence
directly from RSI.”* Dropping these files into a GPL tree without saying so would do exactly what
that sentence forbids.

## What is here

```
proto/sc/game/telemetry/v1/api.proto     the GameTelemetryService and its three RPCs
proto/sc/game/telemetry/v1/types.proto   every frame type the stream carries
```

Taken verbatim from `github.com/cig-oss/starcitizen-sdk`, SDK release **sc-5.0.4**, commit
`6142464dc436238ea2b69ba714de5605272742ea` (2026-12-18). Nothing is modified — not a line, not a
comment. Keeping them byte-identical is what makes the next upgrade a copy rather than a merge.

## Why vendored rather than fetched

A build that reaches the network is a build that fails on a train. Optimus publishes self-contained
and installs without administrator rights; its build should need no more than a clone. Eighty
kilobytes of text is a small price for that.

## Upgrading

The telemetry API carries no compatibility promise. CIG's own words: *“The Telemetry API is subject
to change. There is currently no guarantee of backward compatibility between game releases.”*

So when a game release breaks the stream, the fix starts here:

```bash
gh release list --repo cig-oss/starcitizen-sdk
gh api repos/cig-oss/starcitizen-sdk/contents/crates/sc-telemetry-proto/proto/sc/game/telemetry/v1/types.proto --jq .content | base64 -d > proto/sc/game/telemetry/v1/types.proto
```

Then rebuild: the generated C# is produced at compile time by `Grpc.Tools`, never committed. A
field that disappeared shows up as a compile error, which is the earliest anyone could learn of it.

Record the SDK release and commit above when you do, and note what changed in `docs/13`.

## What the licence asks of us in return

- **Free, and staying free.** No fee, advertising, sponsorship, paywall or paid bundle. Optimus is
  GPL-3.0 and costs nothing; this stays true.
- **Star Citizen only.** These materials may not be reused for another title or a general-purpose
  product.
- **No gameplay automation.** The terms forbid using the service to automate gameplay or gain an
  unfair advantage. Optimus executes one deliberate action per spoken utterance (§73, §75), which
  is the opposite — but the line is worth re-reading before adding anything that fires on a timer.
