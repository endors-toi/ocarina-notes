# Ocarina Notes' service

The store-only Worker behind Global Play Data. It accepts a player's daily bundle and a
withdrawal, and nothing more: it parses no protobuf, holds no secret and decides nothing. What
counts is decided later, out of the clients' sight, by the private judge, which publishes static
files the companion fetches.

## What it checks

- **The size**: a body above 256 KiB is refused 413.
- **The proof-of-work**: `SHA-256(body ‖ ASCII nonce)` must start with at least `DIFFICULTY` zero
  bits (`[vars]` in `wrangler.toml`). The judge writes the same number into `config.json`, which
  the companion reads, so changing it means changing both and deploying both.
- **The day's budget**: a Durable Object counts the writes and bytes accepted each UTC day, and
  past `WRITES_PER_DAY` or `BYTES_PER_DAY` a call is refused 429 before the bucket is touched.
  R2 is the one piece that bills past its free allowance, and with no cap of its own; the budget
  keeps even a sustained flood of valid calls inside it.
- **Each address's share**: past `WRITES_PER_ADDRESS` accepted calls from one address in a UTC
  day, its calls are refused 429 too, so one machine cannot spend everyone's budget. The address is
  kept only as a hash salted with the day, and for two days.

- **The store's ceiling**: the counter also sums the bytes written inside the last
  `RETENTION_DAYS` (the judge deletes raw submissions older than that), and past `STORE_BYTES`
  every send is refused 507, so storage never passes the free 10 GB. A withdrawal still goes through
  and gives its room back. The service goes dark rather than bill, and reopens as old data expires.

`GET /v1/budget` answers the limits and the last week's counts of writes, bytes and refusals. It is
public, holds nothing about any player, and feeds the judge's health report.
- **The withdrawn marker**: an install that withdrew is refused 410.
- **The key**: an install's first accepted submit stores the SHA-256 of its key, only if none is
  stored yet; every later call must present the same key, or it is refused 403.

Then it writes the body to `raw/<install>/<UTC time>-<first 16 hex of its SHA-256>.pb`. A
withdrawal deletes everything under `raw/<install>/` and writes `withdrawn/<install>`. Nothing
else is ever deleted or rewritten.

## Deploying

From this folder, signed in with `npx wrangler login`:

```
npx wrangler r2 bucket create ocarina-notes-world
npx wrangler deploy
```

The bucket is created once. `npx wrangler deploy` prints the Worker's `workers.dev` address,
which ships in a Release build of the companion as its service address and goes in the judge's
`service.json` as `submit`. The companion never takes the address from a published file, so a
tampered publish cannot redirect players' keys elsewhere.

The counter's Durable Object is wiped only by a migration that deletes its class, and Cloudflare
refuses to delete a class while a binding still names it, so emptying the service renames the
class and its binding together in one new migration.

## Running it locally

A Debug build of the companion never talks to the live service. Its addresses are
`http://127.0.0.1:8787` for this Worker and `http://127.0.0.1:8788` for the published files, both
served by

```
npx wrangler dev --persist-to <a folder outside the tree> --ip 127.0.0.1 --port 8787
```

against a local, simulated bucket kept in that folder, and by `npx wrangler pages dev <the judge's
output> --port 8788`. The private judge's `dev.ps1` runs the pair and the judge between them.
While `wrangler dev` runs, its local explorer API lists, reads, writes and deletes the bucket's
objects at `/cdn-cgi/local/explorer/api/r2/buckets/ocarina-notes-world/objects`, which is how the
judge reads a local bucket. The live bucket is listed in the Cloudflare dashboard's R2 page, or by
the judge through R2's S3 API.
