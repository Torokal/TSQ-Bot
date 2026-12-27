# Project status

_Last updated: 2026-09-25_

## Maturity

TSQ Bot is in **early production use for a single Discord server**. It is not publicly launched: there is no public
invite link and no global command registration. The source code is public under AGPL-3.0.

## Supported hosting

- **Production:** one Docker container on Railway with a persistent volume for SQLite, one replica, no public HTTP
  ([RAILWAY_DEPLOYMENT.md](RAILWAY_DEPLOYMENT.md)).
- **Development:** Windows 10/11 with the .NET 10 SDK ([WINDOWS_SETUP.md](WINDOWS_SETUP.md)).
- Horizontal scaling is not supported (SQLite, single in-process scheduler).

## Formula 1 module (new, 2026-09-25)

- **IMPLEMENTED / TESTED_OFFLINE**: schedule (Jolpica), driver/constructor standings (Jolpica), live lifecycle via OpenF1
  MQTT + REST reconciliation, results and corrections (OpenF1), standings on sprint/race cards, commands, admin, preview,
  doctor, migration `Formula1Module` — covered by fixture/contract/integration tests (no network).
- **Not VERIFIED_LIVE**: no real Discord delivery and no live provider run yet. Provider payload shapes were checked once
  against the public APIs (read-only) on 2026-09-25.
- **BLOCKED**: OpenF1 live access needs a paid sponsor account (owner decision); until then start notifications are
  honestly `NOT_CONFIGURED`. Details and usage terms: [FORMULA1.md](FORMULA1.md).
- Spoiler hold (2026-10-26, branch `fix/f1-delay-daily-reward-summary`): Safety Car / red-flag cards provider event time
  + 70 s (`Formula1:LiveIncidentSpoilerDelaySeconds`, was 30), disqualification cards first-recorded time + 40 s (new
  `Formula1:DisqualificationDelaySeconds`, was not held). Rows already in the outbox keep their time. TESTED_OFFLINE only.

## Volleyball module — Filenin Sultanları (new, 2026-09-26, branch `feat/volleyball-turkey-women`)

- Scope: **Türkiye women's senior national team only** ([volleyball/VOLLEYBALL.md](volleyball/VOLLEYBALL.md)).
- **VERIFIED_LIVE (provider read only)**: FIVB VIS returned real 2026 Türkiye women's matches (VNL 2026 + EuroVolley 2026,
  24 matches, set points, UTC times) to anonymous requests; recordings are the contract test fixtures
  ([volleyball/PROVIDER_RESEARCH.md](volleyball/PROVIDER_RESEARCH.md)).
- **IMPLEMENTED / TESTED_OFFLINE**: identity filter, match state machine, reminder / started / set / final cards, dedupe,
  restart/outage safety, shared fetch, doctor/health, commands, migration `VolleyballModule`.
- **NOT verified**: live in-match updates from VIS for a Türkiye match (next match not published yet), real Discord delivery.
- **BLOCKED**: API-Sports Free (no 2026 access). **NOT_VERIFIED**: live-volleyball-api.com (would need an account).
- Module off by default; no production change without owner approval.

## TSQ Live — Twitch + Kick stream announcements (new, 2026-09-26, branch `feat/tsq-live`)

- Scope and rules: [live/TSQ_LIVE.md](live/TSQ_LIVE.md). Creators LORDTORO and NASILYANI69 (Twitch + Kick).
- **IMPLEMENTED / TESTED_OFFLINE**: creator session state machine (multistream dedupe, reconnect grace, bootstrap baseline,
  gap freshness), official-API reconciliation (Twitch Helix, Kick Public API), title sync by editing the same message,
  restart safety, provider-failure isolation, deleted-card replacement without mentions, doctor/health, migration
  `LiveModule`.
- **NOT VERIFIED_LIVE**: no real Twitch/Kick call (credentials not configured), no real Discord delivery, no real `@everyone`.
- **DEFERRED**: webhooks (Kick, Twitch EventSub webhook) — the current deployment exposes no HTTP callback endpoint (not a
  Railway limitation); EventSub WebSocket requires a user access token + refresh-token lifecycle (owner decision).
- Off by default (`Live:Enabled=false`, module gate off); no production change without owner approval.

## TSQ LFG — Oyuncu Bul (new, 2026-09-27, branch `feat/lfg`)

- Scope and rules: [lfg/TSQ_LFG.md](lfg/TSQ_LFG.md). One generic listing lifecycle for any game (no game-specific model).
- **IMPLEMENTED / TESTED_OFFLINE**: `/ekip` (free-text game + details, team size, optional 1/2/3 h), join/leave/full/reopen,
  owner/moderator close with confirmation, lazy + worker expiry, restart recovery, deleted-card handling (`Orphaned`),
  per-user active limit, optional listing channel (`/lfg-admin`), privacy export/delete/retention, race tests (last slot,
  many joins, double click, concurrent creates), migration `LfgModule`. Deleted cards: no message-delete events (Guilds
  intent only) — a throttled one-read check per active card (≤ every 5 min) and an immediate check of the caller's cards at
  the limit orphan them. Offline contract test of the edit route (bot-token PATCH on the channel message, no interaction
  token, allowed_mentions empty).
- **Production (2026-09-27)**: PR #12 merged and deployed, `/ekip` + `/lfg-admin` synced to the main guild; enabling the
  module (`/modules enable lfg`) and the live checks are done by the owner in Discord.
- **NOT VERIFIED_LIVE**: the bot editing its own card through the channel endpoint (expiry/close) has not been observed live.
- **Waitlist IMPLEMENTED / TESTED_OFFLINE** (`feat/lfg-waitlist`): a full team no longer refuses Katıl — the same button
  (🎟️ Sıraya Gir while full) queues the player first come first served (durable `WaitlistOrder`, assigned under the write
  lock); every freed slot (leave, maybe, a larger size, /privacy delete) goes to the first in line in the same write;
  invariant: no free slot while someone waits. Waitlisted players are never pinged and get no voice action; a promoted
  player is Joined for the next notices (no late reminder). Migration `LfgWaitlist` (one nullable column). NOT VERIFIED_LIVE.
- **V2 IMPLEMENTED / TESTED_OFFLINE**: Maybe RSVP (never a slot, never pinged), scheduled start (`EventAt`;
  `ExpiresAt = EventAt + duration`), opt-in 30-minute and start notices through the outbox (current Joined players only,
  once across restarts, never late, none for ended listings or a disabled module), `MentionPolicy.ExplicitUsers` (only
  the LFG notice renderer), optional voice channel + button (moves a member already in voice with Move Members; otherwise
  an honest "open channel" link), migration `LfgScheduledEvents`.
- **Start date IMPLEMENTED / TESTED_OFFLINE**: a full date and time (`05.10.2026 21:30`, `05.10.26 21:30`,
  culture-independent), read in the existing guild time zone (`/setup`, default Europe/Istanbul), DST gaps/overlaps
  refused, 1 minute – 1 year ahead; feeds the same `EventAt` (expiry, notices, card, voice unchanged). No relative starts.
  No new migration.
- **NOT VERIFIED_LIVE**: real user pings, the voice move and the channel link behaviour in Discord clients.
- **Form + owner edit IMPLEMENTED / TESTED_OFFLINE** (`feat/lfg-modal-edit`): `/ekip` has no options and opens a modal
  (game, players, details, start date — empty = now or `27.09.2026 21:30` / `27.09.26 21:30`, no relative times — and the
  voice channel as a native channel select); Discord's five-component modal limit puts the listing duration (1/2/3 h) and
  the two notice opt-ins in a private settings step (native selects) before **İlanı Oluştur**; drafts live only in memory (30 min, owner + guild bound). The card gains
  **✏️ Düzenle** (second row, via the additive `MessageButton.NewRow`): owner-only, same form prefilled; size never below
  the Joined players, start only before the event, `ExpiresAt = (EventAt ?? CreatedAt) + duration`, handled notices never
  repeat or revive, same card redrawn without pings. No migration.
- **Modal UX V3 IMPLEMENTED / TESTED_OFFLINE** (`feat/lfg-modal-edit`, follow-up PR): the main modal is exactly game (text),
  team size (string select generated from 2 … `Lfg:MaxPlayersPerListing`; a range over 25 options is a startup config error,
  never cut), start date (text; no public date picker), voice (channel select) and the two notices (checkbox group, off on
  create, current flags on edit; notices with an empty start are refused with a way back, never dropped). Details moved to
  their own small modal opened from the settings step (📝 Detay Ekle / Detayı Düzenle; empty clears). The card always shows
  the start (`🕘 Başlangıç: Şimdi` for "now"). No migration, command manifest unchanged.
- **V3 merged** (PR #17, `cbd7234`), deployed, command sync dry-run "Nothing to change".
- **Field errors IMPLEMENTED / TESTED_OFFLINE** (`feat/lfg-modal-edit`): Discord's own pre-submit checks are used wherever the
  public API has them (required, min/max length, select choices); everything else is checked after submit and refused as
  `❌ **field**` + reason with **✏️ Formu Düzelt** (the filled form again; a refused voice channel is not re-offered, a text
  outside the input's own limits is not prefilled). The card's start label is bold.
- **NOT VERIFIED_LIVE (V3)**: the string select and the checkbox group inside the modal in Discord clients (rendering,
  preselection on edit, the submitted values), the details modal opened from the settings message.
- **NOT VERIFIED_LIVE**: the voice channel select inside the modal (rendering, clearing, and Discord echoing the preselected
  channel on submit — an edit that only changes the details must keep the voice channel), the duration select in the settings
  step; the modal and settings step in Discord clients, the public follow-up card after the settings step
  and the bot's later edit of that card.
- Off by default (module gate off); commands are registered only by the owner via `scripts/Sync-Commands.ps1`.

## TSQ Quote (2026-09-27, PR #14, live)

- Scope and rules: [quote/TSQ_QUOTE.md](quote/TSQ_QUOTE.md). Stateless utility module: no table, no migration, no worker.
- **IMPLEMENTED / TESTED_OFFLINE**: `/quote message:<id or link> [channel]`; reference parsing (snowflake, discord.com /
  ptb / canary / discordapp.com links, DM and other-server links refused); server-side checks (same guild, message channel
  of this guild, member and bot `ViewChannel` + `ReadMessageHistory` on the channel or the thread's parent, no private
  threads, no age-restricted text into other channels) with one answer for every "no"; Discord text → plain text (mentions,
  markdown, code, timestamps, escapes); ImageSharp card renderer (embedded Noto fonts, greyscale avatar fade, wrapping,
  font shrink, grapheme-safe ellipsis, fallback panel); bounded avatar download (Discord CDN only, 5 s, 4 MB).
- **Message-ID flow IMPLEMENTED / TESTED_OFFLINE**: primary UX `/quote message:<id>` (current channel, or `channel:`; link
  still accepted; never a channel scan); the bot's `ViewChannel` + `AttachFiles` where the command ran is checked before
  anything is read or drawn (`quote.bot_cannot_attach`); an empty text is classified from the returned message
  (attachments/embeds/poll, forward, system, own/mentioning message = no text; a completely empty normal message = content
  probably withheld, `quote.content_unavailable`, no claimed certainty); rendering failures log ids + exception type + trace
  code only; tests assert no log line ever contains the message body, names or avatar url. Invite integer 117760.
- **Message Content (owner decision 2026-09-27)**: the application's Message Content privileged access is on (Developer
  Portal toggle by the owner). Discord documents it as not tied to any gateway event (REST content fields), so the gateway
  Identify stays `Guilds`; no message events, no cache, no listener.
- **Production**: PR #14 merged (`b1a8084`), Railway deployment healthy (single startup, no migration, manifest OK),
  `/quote` synced to the main guild (Create only; every other command Unchanged, re-run dry-run zero diff), module
  enabled by the owner in Discord. Rollback: `/modules disable quote`.
- **VERIFIED_LIVE (2026-09-27)**: a normal member's message that does not mention the bot, quoted by id in the same
  channel: text delivered (Message Content over REST), Turkish characters and wrapping correct, greyscale server avatar
  fading into black, display name + `@username` correct, public `quote.png` follow-up, no pings (owner screenshot).
  Railway log held only `Quote resolved guild=… channel=… message=…` — no text, names or avatar url.
- **Owner-reported working (2026-09-30)**: the other paths (`channel:`, message links, refusals). Not observed in the
  logs here: Railway keeps logs only since the latest deployment and they hold no Quote lines.
- **Apps → Quote IMPLEMENTED / TESTED_OFFLINE** (`feat/quote-context-menu`): MESSAGE command `Quote` (type 3) next to
  `/quote`; the message comes from the interaction payload (REST message reads: zero, test-pinned) and runs the same text
  rules, card builder and renderer; checks: payload message in this channel, bot View Channel + Attach Files, member View
  Channel + Read Message History; works in private threads and age-restricted channels (the card stays where the message
  is); no Message Content dependency. The manifest/sync pipeline now also handles MESSAGE commands (dry-run offline:
  Create `Quote`, everything else Unchanged, no delete). **Not synced, NOT_VERIFIED_LIVE.**

## TSQ Doğum Günü (new, 2026-09-28, branch `feat/birthday`)

- Scope and rules: [birthday/TSQ_BIRTHDAY.md](birthday/TSQ_BIRTHDAY.md). Additive migration `BirthdayModule` (4 new tables).
- **IMPLEMENTED / TESTED_OFFLINE**: `/birthday set|show|remove` (day + month, no year; 29.02 valid), `/birthday-admin
  configure|status|doctor`; reconciliation on the Europe/Istanbul day (startup, every 60 s, just after local midnight):
  one announcement per guild and day (unique guild + local date, staged with the outbox in one transaction, pings only the celebrants,
  never sent the next day), celebrated once a year (unique guild + user + year), temporary role given only by the bot and
  taken back when the next day starts (a role the member already had is never touched), restart/downtime/duplicate-pass
  safe, members who left skipped, role hierarchy problems isolated (announcement still sent, doctor FAILED).
- **Delta (2026-09-28)**: `/birthday-admin set member date` (Administrator or guild owner via `Authorize.Require`; Manage
  Server is not enough; same registration row and date rules; audit log `source=admin`); the announcement now pings
  exactly the celebrants it names (`MentionPolicy.ExplicitUsers`, second and last user-ping producer besides LFG).
- **Delta (2026-09-28, branch `feat/birthday-admin-show`)**: `/birthday-admin show member` — one member's saved day + month
  for an Administrator or the guild owner (same check as `set`, before the database is read; Manage Server refused),
  private and ping-free, audit log `birthday_admin_viewed` without the date. No list, no new data.
- `IGuildGateway.GetMemberAsync` (REST member lookup) added for the member check and the member's current roles.
- **NOT VERIFIED_LIVE**: everything (announcement and its user pings in Discord, `/birthday-admin set` with a real
  Administrator / owner / Manage-Server-only account, role grant/removal and the real hierarchy on TSQ, REST member lookup,
  midnight run on Railway). Off by default. Deployed and synced 2026-09-28 (PR #19, #20); `show` needs a new sync.

## TSQ Döviz & Altın (new, 2026-09-28, branch `feat/currency-module`)

- Scope and rules: [currency/TSQ_CURRENCY.md](currency/TSQ_CURRENCY.md). No own table, no migration, no API key; the only
  worker is the daily 09:00 card (staged into the shared outbox).
- **IMPLEMENTED / TESTED_OFFLINE**: `/dolar`, `/euro`, `/altın` (public cards); Altınkaynak → TCMB (USD/EUR, labelled
  "Gösterge Kuru", bulletin date) / Trunçgil (gram gold) → last good price ≤ 15 min (marked stale) → trace-coded notice;
  tr-TR decimal parsing (`"48,820"` = 48.820), GA never PGA, Türkiye local provider times; dataset cache 60 s / 30 s,
  failed provider skipped 30 s, single flight; `/bot status` line; `/modules` gate (off by default).
- **IMPLEMENTED / TESTED_OFFLINE (2026-09-28)**: commands only in the currency channel `1242464361855848459` (elsewhere a
  private pointer, nothing fetched); daily combined card at 09:00 Europe/Istanbul, catch-up until 09:30, per-instrument
  source/time, outbox key `day:<Türkiye date>` (no second card after restart/overlap, no edit of a sent card), module gate,
  partial/none data handling, no pings.
- **Contract checked live (read-only GET, 2026-09-28)** through the module's own HTTP clients and parsers: Altınkaynak
  Currency/Gold, TCMB, Trunçgil — all fields present and parsed. Not a Discord observation.
- **NOT VERIFIED_LIVE**: the commands in Discord (`/altın` registration with the Turkish ı, public defer → card, card
  rendering in clients, the private wrong-channel pointer), the first real 09:00 card and its delivery. `/dolar`, `/euro`, `/altın` are in the manifest but not synced.
- **`/çevir` IMPLEMENTED / TESTED_OFFLINE (2026-09-30, branch `feat/currency-convert`)**: TRY ↔ USD, TRY ↔ EUR, TRY ↔ gram gold
  through the same `MarketQuoteService`; asset → lira uses the provider's buy price, lira → asset its sell price; decimal
  math, display-only rounding; currency channel only; refusals private without a fetch; public card with source/fallback/
  stale labels. NOT synced, NOT VERIFIED_LIVE.

## TSQ Randomizer (new, 2026-09-28, branch `feat/randomizer-module`)

- Scope and rules: [randomizer/TSQ_RANDOMIZER.md](randomizer/TSQ_RANDOMIZER.md). Stateless: no table, no migration, no
  HTTP, no worker, no configuration. Off by default (`/modules enable randomizer`).
- **IMPLEMENTED / TESTED_OFFLINE**: `/zarat` (`1-20`, `2d6`, 1–20 dice, 2–10,000 sides), `/randomsayi` (inclusive, default
  minimum 1, ±1,000,000,000), `/sec` (comma and/or pipe, trim, case-insensitive dedupe, 2–25 options, 100 chars each),
  `/yazitura` (0 → Yazı, 1 → Tura); one `RandomNumberGenerator` source; public cards, private refusals, no pings,
  defused option text; `/help` and `/modules` through the manifest/registry.
- **NOT VERIFIED_LIVE**: everything in Discord (command registration incl. the `seçenekler` option name with `ç`, card
  rendering, private refusals). In the manifest but not synced.

## TSQ Saat Dönüştürücü (new, 2026-09-28, branch `feat/timezone-module`)

- Module `timezone`, command `/saat time:<HH:MM>`. Stateless: no table, no migration, no HTTP, no worker, no cache, no
  configuration, no new package. Off by default (`/modules enable timezone`).
- **IMPLEMENTED / TESTED_OFFLINE**: `H:MM`/`HH:MM` with `:` or `.` (ASCII digits, culture-independent), read as today in
  Europe/Istanbul; rows for Europe/Istanbul, Europe/London, America/New_York, America/Chicago, America/Los_Angeles through
  `TimeZoneInfo` (DST rules tested on both sides of the UK/US switches); "Previous day"/"Next day" marks; one Discord
  timestamp (`t` + `R`) for the single instant; public card, private refusal, no pings.
- **IMPLEMENTED / TESTED_OFFLINE** (source time zone): optional `timezone` option with autocomplete — `tr`, `uk`, `ny`,
  `chicago`, `la`, `utc` and aliases (`pdt`/`pst`/`pt`, `est`/`edt`/`et`, `cst`/`cdt`/`ct`, `gmt`/`bst`, …; case-insensitive,
  zones never offsets); "today" = the source zone's date; wall times skipped or repeated by a DST switch are refused.
  Without the option the card is unchanged.
- **IMPLEMENTED / TESTED_OFFLINE** (V2, branch `feat/timezone-date-to-now`): optional `date` (`DD.MM[.YYYY]`, year = source
  zone's current year, DST gap/overlap checks kept), optional single target `to` (shared alias catalog, Asia/Tokyo added as
  source/target, not on the default board), `time:now` (clock instant; refused with `date`), raw copyable timestamp field.
  NOT VERIFIED_LIVE, not synced.
- Linux: the runtime base image (`mcr.microsoft.com/dotnet/runtime:10.0`, Ubuntu Noble) installs `tzdata`; no Dockerfile
  change needed.
- **NOT VERIFIED_LIVE**: everything in Discord (registration, card rendering, the Linux zone data in the Railway
  container). In the manifest but not synced.

## TSQ Çekiliş (new, 2026-09-29, branch `feat/giveaway-module`)

- Module `giveaway`, command `/giveaway create|end|cancel|reroll` (Manage Server). Tables `giveaway` and
  `giveaway_winner` (additive migration `GiveawayModule`), worker `GiveawayWorker` (~30 s). Off by default
  (`/modules enable giveaway`).
- **IMPLEMENTED / TESTED_OFFLINE**: form validation (duration `30m`/`2h`/`1d 12h`/`30dk`/`2s`/`1g`, 1 min–30 days;
  1–10 winners; prize ≤ 100, description ≤ 500), channel permission precheck, card post incl. ambiguous-send reconciliation,
  bot 🎉; draw from all reaction pages (contract test with 237 users over 3 pages), bots/duplicates/removed reactions
  excluded, members who left skipped, unbiased partial Fisher–Yates; result card edit, winner-only ping via the outbox;
  end/cancel/reroll (earlier winners excluded, fallbacks), restart catch-up, draw-once under worker/end/cancel races,
  backoff when Discord cannot be read, orphaning of deleted cards, privacy export/delete.
- **NOT VERIFIED_LIVE**: everything in Discord (command registration, modal, 🎉 on the card, reading real reactions,
  edits, the winner ping). Add Reactions is a hard requirement (no giveaway, row or card without it); invite integer
  84992 → 85056 (117760 → 117824 with Attach Files) — the live bot role still needs Add Reactions granted. Disabling the
  module stops new giveaways only; started ones finish with their announcement. In the manifest but not synced; not
  merged, not deployed.

## TSQ Özet (new, 2026-09-29, branch `feat/summary-module`)

- Module `summary`, command `/ozetle` (no options; members with any one of `Summary:AllowedRoleIds` — six role ids by
  default — checked at run time before anything is read). Stateless: no table, no migration, no background job, no
  message listener or cache (gateway Identify stays Guilds). Off by default (`/modules enable summary`).
- Gates (2026-09-29, branch `feat/summary-role-gate-and-new-messages`): role gate (any-of, names from the guild cache,
  defused, deleted role shown by id); after TSQ Bot's own earlier summary (its user id + exact title) at least 100 new
  member messages, found by a newest → oldest scan of at most 10 pages that fails closed when inconclusive (first summary:
  MinMessages); channel/thread cooldown 120 s after a posted summary only (AI or post failure: 10 s). Deployed (#33),
  NOT_VERIFIED live.
- Spoilers (branch `feat/summary-spoilers`): `||…||` → `<spoiler>…</spoiler>` in the transcript (all spans, literal tags
  defused, closed when a long message is cut); prompt rules (only inside `||…||` with a non-revealing
  `**Spoiler (konu):**` label, `konu belirtilmemiş` fallback, no leak into Ana konu / headings / plans / atmosphere, no mixing
  of topics, no invented spoilers); output converts `<spoiler>`/`\|\|` to native `||` and closes an unclosed one; the
  2000-char split never cuts inside a spoiler (an oversized one is closed and reopened). TESTED_OFFLINE; model compliance
  NOT_VERIFIED (no live inference). Deployed (#35); first live run after it mentioned spoilers only generically (no `||`).
- Display names (branch `fix/summary-display-names`): live summaries had become over-anonymous ("bir kullanıcı …") although
  the transcript carries server display names; the prompt rule "names only when really needed" is replaced by: use the
  display name when a view, question, joke, experience, plan or action belongs to one person; no "bir kullanıcı" when the
  name is known; at most 2–3 names per bullet; plain names from the transcript only; attribution and spoiler rules
  unchanged. Deployed (#36); natural names VERIFIED_LIVE 2026-09-29.
- Grounded generation mode (2026-10-03, branch `fix/summary-grounded-context`): `Summary:GenerationMode` Legacy (default,
  unchanged request and output) | Grounded. Grounded sends one JSON record per message (request-local reference, display
  name, the real reply link, bounded one-level reply context from data already read, cut/context flags), asks for one JSON
  answer whose visible texts carry verbatim quotes, checks structure/sources/quotes/spoiler provenance in code and renders
  the same Markdown; a refused answer is not published, repaired, retried or replaced by Legacy. One inference per run in
  both modes; gates, cooldowns, logging and privacy unchanged. TESTED_OFFLINE; limited real-model comparison on two
  synthetic snapshots (4 requests): no critical meaning error, source error, spoiler leak or truncation in the two Grounded
  runs (Legacy merged two separate conversations once). The checks are structural: they do not prove the model's reading
  of a source is right. Output used ~76% of the 2000-token cap.
- **Current state (2026-10-03): production runs Legacy; the Grounded code is merged but switched off**
  (`TOROSQUAD_Summary__GenerationMode=Legacy`). Grounded was enabled after #54 and rolled back the same day: of three live
  runs on real 100-message windows, one was published (output 1661 of 2000 tokens) and two were cut off at the 2000-token
  cap (`finish_reason=length`, `validation=Truncated`) — refused as designed, nothing posted, no retry, no Legacy fallback.
  The two small synthetic snapshots (32–36 messages) had not been representative of real output size. The one published
  live result shows the path works end to end; it is not evidence of general reliability, and its meaning was not checked
  against the source. Going back to Legacy restored the command's availability — it does not mean the meaning-accuracy
  improvement is done: Legacy still has the errors that motivated Grounded (merged conversations, question → event).
- Compact grounded contract (2026-10-03, branch `fix/summary-grounded-compact`): contract `"v":2` with short keys (`t`,
  `e` as `[reference, quote]` pairs, optional `s` only on a spoiler claim, no null fields); the earlier shape is refused. Volume
  bound in the prompt and in the reader: claims of all points plus plans ≤ 8, ≤ 2 claims per point, ≤ 3 plans, ≤ 3 quotes per
  text (one is the norm), quote ≥ 3 characters; an answer over the bound is refused as a whole (`Limit`), never trimmed.
  Legacy path, model settings, `GroundedMaxOutputTokens` 2000 and all gates unchanged. TESTED_OFFLINE. Offline rewrite of the
  two earlier synthetic v1 answers: −21 % / −23 % characters (not measured tokens), same visible text and source matches.
  **Model check (2 requests, synthetic 100-message fixtures, local harness): both answers were valid v2 JSON with
  `finish_reason=stop` but over the volume bound (16 and 10 claims; 1858 and 1341 output tokens) and were refused — NOT
  PASSED.** The second request used a strengthened volume rule; it reduced the volume but not below the bound. Grounded
  stays off in production; re-enabling needs the owner's approval. See `docs/summary/TSQ_SUMMARY.md`.
- Flat grounded contract (2026-10-03, PR #56 merged `ac55c45`, deployed; production stays Legacy): contract `"v":3` — each point carries its own
  topic, text, evidence pairs and optional spoiler topic (no nested claims); v1/v2 answers are refused. Source safety and the
  display target are separated: up to 12 candidate points and 4 candidate plans are ALL checked (sources, verbatim quotes,
  context-only, spoiler provenance, technical references); one error still refuses the whole answer, also in an item that
  would not be shown. If everything checks out, the first 6 points and 2 plans are shown as whole items in the model's
  order — a 7th valid point is no longer a `Limit` failure. Only exact copies (same text, evidence and spoiler nature) are
  shown once; nothing is rewritten, shortened or fuzzily merged. Log line gains candidate/shown counts. Legacy path, model
  settings, `GroundedMaxOutputTokens` 2000 and all gates unchanged. TESTED_OFFLINE (3223 tests ×3).
  **Model check with one frozen prompt (2 requests, the same two synthetic 100-message fixtures, local harness): both
  answers valid, `finish_reason=stop`, `validation=None` — A 6162/1371 tokens (7 candidate points → 6 shown), B 6075/1313
  (6 → 6); all 54 quotes verbatim.** Against the answer keys: no inverted meaning and no wrong attribution in these two
  examples; **one certainty error** (B wrote an unconfirmed item — a member bringing a mouse — as settled; verbatim quotes
  cannot catch that); spoiler display was NOT verified with a real model answer because the spoiler topics were not
  selected (no leak into open text either). Lower-priority defects: plans repeat information from points, 2–3 quotes per
  item, output above the 1200-token optimisation target (about a third of the cap left).
  **Targeted check C (1 request after the merge, same prompt and contract; new synthetic fixture with an invented series as
  a main topic, an unconfirmed task and an explicit correction): 6284/1510 tokens, `stop`, `validation=None`, 30 quotes
  verbatim, 8 candidate points → 6 shown. Operation and meaning passed (the unconfirmed task was reported as not certain;
  the correction was kept). Spoiler display did NOT pass: the model wrote two labelled spoiler points but ranked them last
  (not shown) and their text did not summarise the hidden content; no leak into open text.** 490 tokens (24.5 %) of the
  cap were left. Spoiler display with a real model answer is still unverified.
  **Narrow spoiler fix (branch `fix/summary-grounded-spoiler-selection`, NOT merged): prompt rules (a spoiler mark does not
  mean "skip"; the hidden event is summarised in its own point; an empty meta sentence is not enough; importance follows
  the conversation) and one selection rule (if none of the first 6 points quotes a hidden span, the first later verified
  point that does replaces the last shown one; only verified evidence earns it). TESTED_OFFLINE (3233 tests ×3). Model
  re-check on fixture C with the frozen candidate (1 of 2 allowed requests): 6713/1379 tokens, `stop`, but
  `validation=Limit` (4 quotes on four texts; the limit is 3) and NO spoiler point at all — NOT PASSED; B was not run.**
  No leak into open text. The selection rule could not be exercised by real model output.
  **Diagnosis (2026-10-04, no code change): fixture C's input is intact (hidden spans present verbatim, not context, not cut);
  the refused DeepSeek answer had 31/31 verbatim quotes — the refusal was the 3-quote limit only — and no spoiler point. One
  GLM-5.3-Flash request with the same frozen prompt (no `thinking` field, `reasoning_effort: low`): valid, 5965/1244 tokens,
  but no spoiler point either.**
  **Required spoiler coverage + five-quote ceiling (same branch, PR #57 draft, NOT merged; contract v3 unchanged): records with
  a hidden part carry `"sp":true`; the window records among them are listed after the records block as required spoiler
  sources; the reader refuses an answer in which a required source is not quoted from its hidden part by a spoiler point
  (`MissingRequiredSpoiler`), reserves the fewest covering points (max 3) among the 6 shown, and refuses coverage that needs
  more (`SpoilerPointLimit`). `MaxEvidence` is a safety ceiling of 5 (prompt target unchanged: 1, or 2–3). TESTED_OFFLINE
  (3249 tests ×3). Model check on fixture C, one frozen candidate, 2 requests: DeepSeek 6876/957 tokens — no spoiler point;
  GLM 6106/1543 (145 reasoning) — summarised the hidden events correctly but under a new top-level field outside the
  contract; both refused with `MissingRequiredSpoiler` — NOT PASSED.** The coverage check worked as a guard; it did not make
  either model write a contract-conforming spoiler point. Spoiler display with a real, conforming model answer is still
  unverified.
- Grounded contract v4 (2026-10-04, branch `fix/summary-grounded-v4-spoilers`, draft PR, NOT merged; supersedes the v3
  spoiler approach of PR #57 if accepted): hidden information is a top-level `spoilers` array (always present, `[]` when
  nothing is hidden) instead of specially labelled points; the `s` field is gone; v1/v2/v3 answers are refused. `main`,
  `points`, `plans`, `atmosphere` are open — a quote from a hidden span there refuses the answer; hidden evidence is valid
  only inside `spoilers`. Every required spoiler source must be quoted from its hidden part by a `spoilers` item
  (`MissingRequiredSpoiler`). Rendering: `## Spoilerlar` with `- **topic:** ||text||`, only when there is an item. Points
  and spoilers do not compete for places; the v3 reservation rules and `SpoilerPointLimit` are removed. Bounds: 8 candidate
  points (6 shown), 4 spoiler items, 4 candidate plans (2 shown), 5 quotes per text. Input metadata (`"sp":true`, required
  sources line) kept. Legacy path, model settings, `GroundedMaxOutputTokens` 2000 and all gates unchanged. TESTED_OFFLINE
  (3242 tests ×3). **Model check on fixture C, one frozen candidate, 2 requests: GLM-5.3-Flash PASSED the agreed criteria —
  6138/1311 tokens, `stop`, 16.1 s, `validation=None`, 3/3 required sources covered, the hidden events really summarised and
  rendered as `||…||` under `## Spoilerlar`, safe topic, no leak, unconfirmed task kept unconfirmed, correction kept.
  DeepSeek V4.1 Flash: the request timed out at 25 s — no answer to evaluate (not retried).** Seen in the GLM answer: one
  probably wrong count ("7 people"), an inferred "CS", plans repeating points, 3 quotes on most texts, summary over 2000
  characters (two messages). One synthetic success is not a guarantee of accuracy; NOT VERIFIED_LIVE. Grounded stays off in
  production; which model, a short supervised live window and closing PR #57 are the owner's decisions.
- Grounded two-stage pipeline (2026-10-04, same draft PR, NOT merged): at most TWO inferences per Grounded run. Generator
  `GroundedGeneratorModel` (default `glm-5.3-flash`, no `thinking` object, `reasoning_effort: low`) writes the v4 draft →
  the reader → only an accepted draft goes, with the same records and required spoiler sources, to the reviewer
  `GroundedReviewerModel` (default `deepseek-v4.1-flash`, `thinking: disabled`) for a factual review (inverted meaning,
  later corrections/updates, changed counts, question/suggestion/opinion as fact, speaker mix-ups, anything the records do
  not state explicitly) → the reviewed full v4 answer replaces the draft and passes the same reader from scratch → render.
  Any failure of either stage = no public summary; no retry, no third request, no legacy fallback; the success cooldown
  starts only after the final post. Both stages are logged separately (model, tokens as reported or `unknown`, latency,
  total), never content. In Grounded mode the same transient transcript is therefore sent to the provider a second time
  (documented); Legacy stays one request and production stays Legacy. TESTED_OFFLINE (3268 tests ×3). **One pipeline run
  on fixture C: generator 6138/1212 tokens, 15.6 s, `validation=None`; reviewer 9294/1396 tokens, 7.4 s,
  `validation=None`; total 23.0 s. The reviewer removed the game name that the records never state and tightened one
  sentence; spoiler section and 3/3 coverage kept; unconfirmed task still unconfirmed; corrections kept — PASSED the agreed
  criteria.** Not exercised: the outdated-count error did not occur in this draft. Not improved: plans still repeat points.
  One synthetic run; NOT VERIFIED_LIVE.
  **Fixtures A and B through the frozen pipeline (4 requests, no retry, no timeout): all four stages `stop` and
  `validation=None`; A 5996/932 + 8841/1087 tokens, 12.5 s total; B 5946/1284 + 9177/1477 tokens, 13.3 s total. B: clean on
  every critical check — two spoiler items for two productions, 2/2 coverage, real content hidden, no leak; unconfirmed
  things kept unconfirmed; rumour, disagreement and both corrections right. A: no inversion, wrong person or stale state, but
  two low-severity findings in the critical classes that the reviewer left untouched — the game name attached to the
  training although the records name it only for the crash, and a hedged cause ("seems so") written as established.** The
  reviewer changed nothing in A and removed a supported detail ("LAN") in B. Gate: operation and B met; A not fully under a
  strict reading — merge NOT recommended by the agent; owner's decision.
  **Reviewer rules narrowed (reviewer prompt only: support must be local to the event, hedges and causal strength are kept,
  supported details are not removed; 3273 tests ×3) — the one re-run on fixture A could not evaluate them: the GLM generator
  request TIMED OUT at 25 s, the reviewer was not called, nothing was retried.** The new rules are therefore untested by a
  model. GLM latency on these fixtures ranged from 5.8 s to over 25 s (one timeout in seven requests).
  **Final repeat on fixture A with the frozen candidate (2 requests): generator 5996/867 tokens, 5.5 s; reviewer 9388/1055
  tokens, 6.7 s; both `stop` and `validation=None`. The draft again carried both target errors and the reviewer corrected
  both — the game name was detached from the training and kept only for the crash it is stated for; the hedged cause is
  hedged again — and it also restored a dropped step, removed two more unsupported details and added a supported one. No
  regression against the answer key.** Offline gate met: PR #58 is an offline merge candidate (agent's assessment); it is
  NOT VERIFIED_LIVE, not an approval to enable Grounded, and the generator's latency risk (one 25 s timeout in eight
  requests) remains open. Two synthetic examples are not a guarantee of accuracy or of never being cut off; NOT VERIFIED_LIVE.
- **Current state (2026-10-04): PR #58 merged (`980afd6`) and deployed — DEPLOYED_LEGACY_GROUNDED_AVAILABLE_OFF.** Production
  runs `TOROSQUAD_Summary__GenerationMode=Legacy`; the grounded pipeline is in the build but not used. Merging it is not a
  live approval of Grounded.
- Grounded canary (2026-10-04, branch `feat/summary-grounded-canary`): `Summary:GroundedCanaryChannelIds` (default empty =
  no canary). Mode per run, decided once from the interaction's own channel or thread id: global `Grounded` → Grounded
  everywhere; else an EXACT id match in the list → Grounded; else Legacy. No wildcard, no parent/category/guild
  inheritance; a thread counts by its own id. Stage-specific deadlines: `GroundedGeneratorTimeoutSeconds` 35 (the generator
  request took 5 to 25+ s in the checks and timed out once at 25 s), `GroundedReviewerTimeoutSeconds` 25; the legacy
  request keeps `RequestTimeoutSeconds` 25. Still one call per stage, at most two per grounded run, one per legacy run.
  Logs: `mode_source` (Legacy|Global|Canary) and `failed_stage` (none|generator|reviewer). `/bot status` shows the global
  mode, the canary channel COUNT and the two grounded models. No prompt or contract change, so no model check was run.
  TESTED_OFFLINE. The canary list stays EMPTY in production until the owner names a channel or thread id; turning a canary
  off is a manual configuration change and redeploy, not an automatic rollback.
- **Live Grounded evaluation (2026-10-04) — GROUNDED_LIVE_EVALUATION_STOPPED, PRODUCTION_LEGACY.** By the owner's decision
  Grounded was enabled globally in production twice (`mode_source=Global`, canary list empty). Three real 100-message
  attempts in total, 0 public Grounded summaries, 3 generator-stage failures: (1) generator timeout at 35.005 s; (2) the
  generator answered in 31.267 s (HTTP 200, `finish_reason=stop`, 5983 input / 1285 output / 0 reasoning tokens) and the
  strict reader refused the draft with `validation=Limit`; (3) second window: the generator answered in 5.344 s (HTTP 200,
  `finish_reason=stop`, 5983 / 1133 / 0 tokens, 3232 answer characters) and the reader refused the draft with
  `validation=NotJson`. The reviewer was not called in any live attempt. The first window was closed after two attempts
  (stop criterion: 2 operational failures within the first 10 real attempts), the second after one, both by rolling back
  to `TOROSQUAD_Summary__GenerationMode=Legacy` by hand. Two more commands in the first window ended at the
  100-new-message gate without an AI request and are not attempts. UNKNOWN and not recoverable, because answer content is
  never logged and the diagnostics came after each attempt: which `Limit` bound the second draft broke, and why the third
  draft was not one JSON object. The live attempts differ from the synthetic checks: the generator took 31-35+ s in the
  first window (5-22 s on the fixtures) and neither a `Limit` nor a `NotJson` refusal had occurred on contract v4.
  NOT VERIFIED_LIVE.
- Limit diagnostics (2026-10-04, branch `feat/summary-grounded-limit-reason`): a `Limit` refusal now names the first
  safety bound the reader met — `limit_reason` AnswerChars | CandidatePoints | CandidateSpoilers | CandidatePlans |
  EvidencePerText | TextChars | TopicChars | QuoteChars | RenderedChars (None for every other outcome) — and
  `limit_value`, the size that broke it. The validation line also carries `raw_answer_chars`, `candidate_spoiler_count`
  and `rendered_chars`; a number the reader did not reach is `unknown`, never a made-up 0 (`evidence_count` and the
  candidate counts of a refused answer used to be logged as 0). Names and numbers only, no content. No bound, prompt,
  model, contract or deadline changed; no model request was made. Merged and deployed (#60).
- NotJson diagnostics (2026-10-04, branch `feat/summary-grounded-not-json-reason`): a `NotJson` refusal now logs
  `not_json_reason` Envelope | CodeFence | MalformedJson | RootNotObject (None for every other outcome). Envelope: after
  the one supported enclosing fence the answer does not start with `{` and end with `}`; CodeFence: a leading fence in
  another shape; MalformedJson: brace to brace but not valid JSON; RootNotObject: valid JSON of another kind. Strictness
  is unchanged: no object is searched for inside the text, no text is cut away, nothing is repaired, the fence tolerance
  is the same, no repair request. An empty answer stays the provider client's own failure (EmptyOutput). The parser's
  message, the answer's first or last characters and a fence's language are not logged. No model request was made.
  TESTED_OFFLINE.
  Grounded stays off in production; re-enabling needs the owner's approval.
- One summary = one AI request in Legacy (production): OpenCode Go `POST /zen/go/v1/chat/completions`, model `deepseek-v4.1-flash` (API id
  verified from the live `/models` list), `thinking: disabled` **without** `reasoning_effort`, temperature 0.3, top_p 0.9,
  `max_tokens` 1200, no tools, 25 s timeout, **no retry, no fallback model, no second pass**. Fresh random
  `x-opencode-session` per summary; honest User-Agent `TSQBot/<version> SummaryModule`. Key only from `OPENCODE_GO_API_KEY` (redacted); without it `/ozetle`
  says "not configured" and nothing else is affected. _Superseded by the 2026-12-17 entry (official DeepSeek API,
  `deepseek-flash`, `DEEPSEEK_API_KEY`); kept as history._
- **IMPLEMENTED / TESTED_OFFLINE**: member-only transcript (bots incl. earlier summaries, webhooks, system events out),
  oldest → newest, newest 100, mention/role/channel/emoji/timestamp normalization, links → `[link: host]`, attachment and
  sticker placeholders, 1500-char message cap and 40k transcript cap (newest kept), delimiter/fake-line injection defused;
  fixed system prompt with untrusted-data and attribution rules; deterministic clean-up (fences, preamble, exact
  `# Son Mesajların Özeti`, `##` headings, defused `@everyone`/`@here`) and 2000-char split at section/bullet/line/space;
  zero AI requests on every refusal (config, channel type, member/bot permissions, too few messages, withheld content,
  Discord read failure); cooldowns (30 s member / 60 s channel after a produced summary, 10 s after a failed request),
  one run per channel, at most two bot-wide without a queue; 400/401/403/429/5xx/network/timeout each after exactly one
  request; logs with ids, counts, tokens, latency and outcome only.
- **Observed live (2026-09-29, #29 deployed, `/ozetle` synced)**: the command runs; 100 real member messages were read
  through Message Content; OpenCode Go accepted the bot's request (HTTP 200, honest User-Agent). That first run returned no
  text — all 900 `max_tokens` went to hidden reasoning (`finish_reason: length`) — and was answered privately with nothing
  posted, as designed. With `max_tokens` 2500 (#30) the second live run spent all 2500 on reasoning too. Two diagnostic
  requests with the synthetic A/B transcript: the production request reasoned 2427 tokens and was cut off; the same
  request with `thinking: disabled` used 0 reasoning, ~640 answer tokens, ~7 s, correct format. Hence thinking disabled
  and `max_tokens` 1200 (#31).
- **VERIFIED_LIVE (2026-09-29, #31)**: a produced summary posted publicly in the channel (owner screenshot + log
  `inference ok … finish_reason=stop latency_ms=3588`, `posted parts=1`): exact title, `##` sections incl. the optional
  plans section, attribution wording.
- **Intermittent with #31**: the next run in another channel spent all 1200 tokens on reasoning (thinking disabled +
  `reasoning_effort: low` together); a diagnostic with a compact prompt did the same at 2000. DeepSeek documents
  `reasoning_effort` as a thinking-mode setting, so the pair is contradictory. Last diagnostic (synthetic transcript, same
  production prompt/settings, `thinking: disabled` alone): 0 reasoning, 757 tokens, 8.4 s, `stop`, complete format. Hence
  `reasoning_effort` is no longer sent with thinking disabled. VERIFIED_LIVE with #32 in the channel that had failed
  before (reasoning_tokens=0, 444 tokens, 5.4 s, posted).
- **NOT VERIFIED_LIVE**: the 2000-character split, thread handling, the role gate, the 100-message gate and the 120 s
  channel cooldown.

## TSQ Özet failure messages and /bot status (2026-10-26, branch `fix/f1-delay-daily-reward-summary`)

- A member saw "Özet servisi şu anda kullanılamıyor … Takip kodu: TS-2RPEUU59". That message means the AI request ended in
  Network, HTTP 5xx, 401/403 or another 4xx (not a timeout, 429, empty/invalid answer, Discord read or post). Railway log
  (read-only, 2026-10-26): `Summary [TS-2RPEUU59] inference failed failure=Unauthorized status=401
  provider_error=authentication_error model=deepseek-v4.1-flash latency_ms=328 generation_mode=Legacy` — the history scan
  had succeeded (100 messages). Every /ozetle inference of the current deployment (since 2026-10-10 21:54Z) since
  2026-10-19 13:52Z failed the same way (8 runs, ~300 ms, 0 successes): OpenCode Go rejects the configured API key (the
  key is set — an unset key answers "not configured" without a request). Cause = key/account side (revoked, expired,
  rotated or subscription ended); which of these is NOT_VERIFIED. No summary code changed between 2026-10-04 and this
  branch. Fix is the owner's: a valid key in `OPENCODE_GO_API_KEY` (Railway), no code change needed for that.
  Official context (to investigate, not proven for our account): OpenCode moved to a v2 Console; keys from the old console
  were imported as `Legacy: <email>` service accounts, expired keys return 401 and cannot be renewed (create a new
  personal key under Account → Personal API keys). `https://opencode.ai/zen/go/v1` is still supported and routes to the
  same backend as the canonical `https://opencode.ai/inference/go/openai/v1` (no removal date). The Go docs describe Go as
  meant for OpenCode and other coding agents ("typical coding-agent traffic", stable session id); Discord summaries are
  not that, so the usage terms are unclear for this module.
- Still open, separate from the 401: Codex finding B5 — when the first part of a multi-part summary is posted and a later
  part fails, the history scan can treat the first part as a completed summary and start the 100-new-messages rule. Not
  addressed here.
- Change (no provider, model, mode, timeout, retry or fallback change): each failure has its own member message — 401
  authentication refused, 403 access/permission/policy refused (new category `Forbidden`; not necessarily a bad key),
  other 4xx request/model/account setting, 429 a limit (with the provider's Retry-After when sent, shown only, capped at
  1 h), 408 and timeouts "not ready in time", 5xx/network "try again later". `/bot status` shows the last failure's HTTP
  status, provider code (sanitized short code, never the body) and trace code (memory only). TESTED_OFFLINE.
- `/bot status` cut its fields at Discord's 25: with one field per module (16) the list came to 35 and TSQ Özet's two
  health lines (positions 30–31) were never shown. The module states are now one field (20 fields in total); a test
  checks the production wiring fits. TESTED_OFFLINE.

## TSQ Sor — AI questions, conversation memory, member identity (new, 2026-10-26, branch `feat/sor-module`)

_Provider, limits and web lines below are superseded by the 2026-12-17 entry (direct DeepSeek API, automatic web research,
new limits); kept as history._

- `/sor soru:… [gizli] [yeni] [kisi]`, `/hafizam`, `/tsq-admin modul:sor` (status, limits, context, allow/remove channel and
  role, usage, doctor). Module `sor`, off by default; migration `SorModule` (8 additive `sor_*` tables). One request per
  question to the SAME OpenCode Go key/endpoint as TSQ Özet; Sor's own explicit profile starts equal to Özet's legacy one
  (`deepseek-v4.1-flash`, thinking disabled, no reasoning_effort, 0.3/0.9, 1200 tokens, 25 s). The OpenCode Go wire format
  and transport moved to the shared `ToroSquad.Ai` project; Özet's request bytes are unchanged (regression tests).
  Details: [sor/TSQ_SOR.md](sor/TSQ_SOR.md). IMPLEMENTED, TESTED_OFFLINE (fake provider, real SQLite, fake clock).
- Closing review (same branch): stable per-conversation `x-opencode-session` for Sor (Özet unchanged), separator grammar
  that never cuts an answer or shows the block, conservative self-statement checks (quote, reported speech, hypothetical,
  joke/don't-save, negation, first person, support), deterministic note selection, Discord calls behind a testable adapter.
  IMPLEMENTED, TESTED_OFFLINE.
- NOT done: push, PR, deploy, command sync, live Discord test, real-provider quality/latency check. The production model
  override (if any) was not checked.
- OPEN external condition: the OpenCode Terms of Use allow use only for "your own internal use" and "not on behalf of or for
  the benefit of any third party"; Go is described as designed for coding agents. A community bot (Sor, and Özet alike)
  needs the provider's written clarification or a suitable plan before live use — not only an owner decision. The Özet
  `401 authentication_error` entry below is a separate access issue.
- _Superseded by the 2026-12-17 entry below:_ provider (OpenCode Go → official DeepSeek API), model, `x-opencode-session`,
  default limits (10 s / 30 / 300 / concurrency 1) and "no web access" above describe the state before that change. The
  OpenCode Terms of Use condition no longer applies to the new provider; DeepSeek's terms are handled there.

## Direct DeepSeek API, automatic web research, new /sor limits (2026-12-17, branch `feature/discord-direct-deepseek`, local only)

Status: **IMPLEMENTED + TESTED_OFFLINE** (scripted fakes only; no real DeepSeek request was made). Nothing is VERIFIED_LIVE.
Local branch only: not merged to `main`, not pushed, no PR, not deployed. No migration (no schema change) and no
Discord command sync (command shapes unchanged) are needed for it.

- **Provider**: TSQ Sor and TSQ Özet no longer use OpenCode Go. Both call the official DeepSeek API directly —
  `POST https://api.deepseek.com/chat/completions`, model `deepseek-flash`, `Authorization: Bearer <DEEPSEEK_API_KEY>`.
  Every request sends `thinking: {"type":"disabled"}` (explicitly; the API defaults to thinking on), `safety_check:
  {"level":"high"}`, `stream: false`, `max_tokens`; never temperature, top_p, reasoning_effort, tool_choice,
  response_format, user ids or a session header. `x-opencode-session` and all OpenCode code are removed. Shared transport in
  `src/ToroSquad.Ai` (`DeepSeek`, `DeepSeekChatClient`, `DeepSeekApiKey`): one send per call, no retry, no fallback model,
  no redirects, no cookies, response capped at 512 KiB, honest User-Agent `TSQBot/<version> SorModule|SummaryModule
  (+https://github.com/Torokal/TSQ-Bot)`; the key is attached only after the final URI is verified to be the official one.
- **Secret**: `DEEPSEEK_API_KEY` (plain Railway variable, no prefix; `TOROSQUAD_DEEPSEEK_API_KEY` or Development
  user-secrets also resolve), configuration only, one key for Sor and Özet. `OPENCODE_GO_API_KEY` is never read for
  DeepSeek; it stays in the redaction list and can be deleted after the live check. Set with
  `railway variable set DEEPSEEK_API_KEY --stdin --skip-deploys` (value via stdin only).
- **Former settings** never fail startup: `Sor:BaseUrl`, `Sor:Model`, `Summary:BaseUrl`, `Summary:Model`,
  `Summary:GroundedGeneratorModel`, `Summary:GroundedReviewerModel` are compatibility checks — unset/official = fine; known
  former defaults (`https://opencode.ai/zen/go/v1/` ±slash, `deepseek-v4.1-flash`, `glm-5.3-flash`) map to the official
  target with one warning naming the setting (never the value); any other value closes only that module's AI path (no
  request, key never sent; `/bot status` and `islem:doctor` name the setting). `Temperature`, `TopP`, `ReasoningEffort`,
  `Summary:GroundedGeneratorReasoningEffort` are accepted and ignored.
- **TSQ Özet**: every profile uses `deepseek-flash`, thinking disabled, never web search — Legacy 1200 tokens / 25 s;
  Grounded generator 2000 / 35 s and reviewer 2000 / 25 s (same model, two tasks). `Summary:DisableThinking=false` may
  enable thinking for the Legacy request only. Published summaries carry `-# Yapay zekâ tarafından oluşturuldu; hata
  içerebilir.` directly under the title (display only; the title stays first so earlier-summary detection still works).
  New member texts for insufficient balance (402) and content-review refusal (400 "Content Exists Risk" / `content_filter`);
  an incomplete answer is treated like an empty one. The health generation line shows mode, canary count and the one model.
  Production mode stays Legacy.
- **TSQ Sor limits**: guild 1000/day (was 300), member 50/day (was 30), cooldown 5 s (was 10), concurrency 5 across all
  guilds (was 1; a 6th is refused at once — no request, no quota), timeouts 25 s normal / 45 s web, `Sor:WebSearchEnabled`
  = true. Bounds unchanged. Stored per-guild limits are kept; an invalid stored combination is only narrowed, never widened
  to the new defaults; admin status shows "sunucu ayarı"/"varsayılan" per limit. One interaction = one request = one quota
  unit. Quota day = guild time zone, reset at local midnight; unfinished requests are closed 45 s + 2 min after start.
- **Automatic web research (Sor)**: the application decides per question (`SorWebPolicy`, Turkish + English signals:
  prices/rates, scores, patches/versions/news/release dates/meta, "güncel/bugün/latest…", a recent year, explicit
  "araştır/search"); never for `kisi`/member questions, mentions, links, secrets, memory intents, personal questions,
  greetings, math or plain general knowledge. Short follow-ups are searched with the previous web question. Only
  DeepSeek's `deepseek_web_search` tool, no options, no tool_choice, no `deepseek_read_url`, no second call, thinking
  disabled. The web request carries only a dated web system prompt and the (defused) question, plus where relevant the
  previous web question, a fixed answer-length sentence and — for a first-person build question — topic NAMES extracted
  from the member's own game notes (never the note) — never history, names, ids, other notes or other members. Web answers
  propose no memory; model-written links are removed.
- **Sources**: shown only for a `url_citation` (code-point ranges) on a URL from a completed search of the same request,
  inside the visible answer and outside code blocks, public HTTPS only (no IP, local/internal hosts, user info, explicit
  port, secret/signed query parameters, > 300 chars); at most 3, numbered ¹²³, as an embed field "🌐 Kaynaklar". History
  stores the clean answer only. A fresh-data question without a verified source shows ONLY the controlled reply "Güncel
  bilgiyi şu an doğrulayamadım." (the model's unverified claim is neither shown nor stored). Every /sor footer carries "🤖 Yapay zekâ tarafından oluşturuldu; hata içerebilir."; the first-use note
  says only the general topic is searched.
- **Admin screens**: status shows "DeepSeek resmî API", model, key Tanımlı/Tanımsız, thinking, web on/off + timeouts +
  since-start counters, limits with source, concurrency, TODAY's usage in the guild time zone (bug fixed: it showed the
  latest stored day), last outcome/class/HTTP/trace. Doctor checks key, fixed endpoint or unsupported setting,
  model/thinking/tokens/timeout/content review, web, former/ignored settings, storage — no request to the AI service or
  the internet. New Sor failure texts for balance (402), content refusal and incomplete ("kullanılamadı"); new capacity
  text "TSQ Sor şu anda yoğun: …".
- **Logs**: ids, categories, counts and timings only (web flag + reason code, failure, HTTP, short provider code, finish,
  latency, input/cached/output/reasoning/safety tokens, searches, server tool counts, citations, sources shown). Never the
  question, answer, search queries, URLs, provider messages, `reasoning_content`, refusal detail, bodies or the key.
- **DeepSeek terms**: §8.1 AI-output disclosure (the notices above); §3.3 end-user information on personal-data processing
  ([PRIVACY_AND_DATA.md](PRIVACY_AND_DATA.md)). Web tool calls are not billed separately since 2026-11-18 (search results
  count as input tokens).
- **Technical acceptance pass (same day, still local)**: four real gaps fixed — (1) the web request carried the raw game
  note (now `SorWebTopic` extracts proper-name topics only; several games → "Hangi oyun ve build için soruyorsun?" without a
  request, quota slot released); (2) the web decision missed 10 of the owner's 18 expected-web questions (now signal
  families: now, latest, price/sale, score, ranking, status, schedule, affiliation, year; meta/research as topic);
  (3) contact data (phone, e-mail, IBAN, address), private conversations and profiles did not block the tool (now they do);
  (4) an unverified current claim was shown under a notice (now only the controlled reply). Also: sources whose citation
  falls in the cut tail are not listed; a `webOutcome` log code separates offered / searched / failed / no source / sourced.
  Tests read the serialized HTTP body through the real `DeepSeekChatClient` over a scripted handler (`SorWebHttpTests`).
- **Rollback**: web only → `TOROSQUAD_Sor__WebSearchEnabled=false` + redeploy/restart (answers and memory keep working);
  full → redeploy the previous `main` build (needs `OPENCODE_GO_API_KEY` again). Live-readiness steps (key, deploy, smoke
  test, first-day watch, member announcement): [sor/TSQ_SOR.md](sor/TSQ_SOR.md) → "Canlıya hazırlık".

## TSQ Ajanda — /ajanda, /gundem (new, 2026-10-28)

- Module `agenda`, two flat commands: `/ajanda [spor] [donem]` (F1, CS2, volleyball; today, tomorrow, 7 or 14 local days;
  never LFG) and `/gundem` (today's rest + tomorrow: sports, LFG and predictions). Off by default (`/modules enable agenda`), no admin
  operations. A view only: no table, migration, worker, configuration, package, provider call, outbox write or AI.
  Sources implement the Core `IAgendaSource` contract in their own modules (F1, esports, volleyball, LFG, predictions);
  Core's `IGuildGateway` gained `GetChannelReachAsync` (can everyone who reads the card's channel also read the source
  channel; `ChannelReachRules` over the gateway cache's roles and overwrites).
- Released: PR #75 merged `0b35935`, Railway deployment `a60a84de` 2026-10-28 13:32Z (clean startup), guild sync applied
  (`/ajanda`, `/gundem` created, 29 unchanged, no prune; guild has 31 commands). Module still off until the owner enables it.
- Predictions in `/gundem` (follow-up): `PredictionsAgendaSource` lists this guild's open, or closed but unsettled,
  predictions whose closing time is today or tomorrow (open ones without a closing time under "Şu an açık öngörüler"):
  title, closing time, open/closed and the card link only — never outcomes, winner, entries, coins, rules or creator; settled,
  cancelled, abandoned and publishing ones are not listed; a missing or removed card is not linked. `/gundem` description
  changed (sync: Update `/gundem`).
- Fix (2026-10-30): predictions were never shown live. The first channel rule accepted another channel only when it was
  open to literally everyone (no role or member denied View Channel), so a predictions channel with any such overwrite was
  hidden even when the card's channel had the same one. Replaced by containment: shown when every reader of the card's
  channel can read the source channel (Discord's View Channel rule over all role combinations; exact against an exhaustive
  cross-check). Hidden items are logged as `agenda_hidden kind reason count` (no titles or channels).
- Fix 2 (2026-10-30): live log after the fix above: `agenda_hidden kind=Predictions reason=Closed count=1`, so the
  predictions channel still counted as narrower than #bot. Predictions no longer use the channel rule at all: they are
  published only in the configured predictions channel and the game is open to the whole guild. Title and closing time may
  therefore appear on a card read by a member who cannot read that channel (owner decision); that member cannot open the
  link. LFG listings and sports card links keep the rule.
- **IMPLEMENTED / TESTED_OFFLINE**: local days per IANA zone (DST, skipped midnights, month/year ends), one "now", the
  shared status rules (no live from old data or from a passed time), placement (date-only, undated, running since before
  midnight, LFG now/passed), module gates, isolated source failures, staleness/coverage/demo/undated/unverifiable lines,
  esports server filters with fail-closed VRS, the followed volleyball team only, F1 sessions without results or race
  control, links only to Sent non-dry-run cards of this guild and module (programme cards only; newest card of a kind;
  not when the outbox recorded the message or its channel gone; only in this card's channel or one every reader of it can read,
  else the official page or command — the last known delivery state, not a live check), LFG active/full/joined
  counting and the channel rule (same channel, or every reader of the card's channel can read it; nothing of a hidden
  listing leaks), one paged
  card within Discord limits with "(devam)" and "➕ N more" lines, /gundem's first page showing both days, one audience
  check per distinct channel (gateway cache, bound 250; an unchecked channel hides its listings and marks LFG incomplete
  without a count), owner-only stateless buttons with 30 min lifetime and
  a 3 s cooldown, refresh after midnight, zero provider calls and no database change on first cards, page changes or
  refresh (EF command capture + SQLite data_version + every row and value compared), predictions without outcomes
  (`AgendaTests`, `AgendaUnitTests`, `AgendaArchitectureTests`).
- **NOT VERIFIED_LIVE**: everything in Discord (card rendering on desktop and mobile, timestamps, buttons, real channel
  audiences, real card links). Live checklist: [agenda/TSQ_AGENDA.md](agenda/TSQ_AGENDA.md).

## TSQ Profil Görseli — /pfp, /banner (new, 2026-10-27)

- Module `pfp`, commands `/pfp [uye] [tur]`, `/banner [uye] [tur]` (native USER option; `tur` Otomatik/Genel/Sunucu).
  Stateless: no table, no migration, no worker, no configuration, no new package or intent, no image processing, no AI.
  Off by default (`/modules enable pfp`). In the manifest (guild sync with scripts/Sync-Commands.ps1).
- **IMPLEMENTED / TESTED_OFFLINE**: the six selection rules and the automatic order; no silent fallback for `Sunucu`;
  picture fields as Present / None / NotReported (an optional field without a hash is "not reported", never a confirmed
  absence: Discord.Net 3.20.1 drops the difference between null and omitted). V1 decision 2026-10-28: only `otomatik` goes
  past a NotReported server picture to the global one, with the real source in the title and a visible note; `sunucu`
  never falls back; read errors are never NotReported; not a member
  (member 404 only) vs failed read (guild/user 404, timeout, 403, 429, 5xx, unexpected data); global banner only via
  Get User; official CDN paths, static PNG / animated `webp?animated=true`, size 2048; SDK default avatar; one public card
  (image field, one "Tam boy aç" link to the same URL, defused name, no pings); private refusals before the acknowledgement,
  one public defer completed exactly once; shared 5 s cooldown keyed on guild + invoking user. Real Discord.Net with a
  recorded HTTP layer: hash/null/omitted mapping and the requests per command (`DiscordPfpProfileContractTests`).
- **NOT VERIFIED_LIVE**: everything in Discord — native picker, real member/user REST answers, animated WebP in the
  clients, card rendering. Live checklist: [pfp/TSQ_PFP.md](pfp/TSQ_PFP.md).

## TSQ Öngörü (2026-09-29, PR #37 merged, deployed, `/ongoru` synced; module off until enabled)

- Module `predictions`, command group `/ongoru` (no default member permissions; every subcommand authorizes itself):
  `yarat` (predictions channel), `cuzdan`, `gunluk`, `tahminlerim`, `liderlik`, `turnuva durum|bitir` (commands channel;
  `bitir` Administrator/owner only). Management lives on the card: 🎯 Tahmin Yap, 🔒 Kilitle, ✅ Sonuçlandır,
  ↩️ İptal / İade (creator with the role, Administrator or owner; checked server-side on every click). Entries: the form
  submit IS the entry (no second confirmation); while the prediction is open the member may ✏️ change outcome and stake
  (only the difference moves) or ↩️ withdraw (stake back; entry kept as `Withdrawn`). The public card no
  longer shows the tournament; each leaderboard shows at most 10. No coin reset command; `/privacy delete` keeps the game
  records. Migration `PredictionEntryLifecycle` (additive: `Revision`, `UpdatedAt` on `prediction_entry`). Tables `prediction_tournament`, `prediction_wallet`, `prediction`,
  `prediction_outcome`, `prediction_entry`, `prediction_ledger`, `prediction_daily_claim`, `prediction_standing` (additive
  migration `PredictionsModule`), worker `PredictionWorker` (~10 s). Off by default (`/modules enable predictions`).
  Shared change: `OutgoingMessage.Select` (optional single-choice string select, omitted from stored payloads when absent).
- **IMPLEMENTED / TESTED_OFFLINE**: form parsing (every field and line, 2–25 outcomes, odds 1.01–1000.00, default odds,
  Türkiye lock date and time in two fields, a date without a time and vice versa refused), private preview, single card per draft (double/parallel publish, ambiguous send reconciliation,
  abandoned uncertain posts), exact channel and role gates with no side effects, atomic entries (one per member and
  prediction, no overspending under parallel confirmations, check inside the write lock), exact deadline, integer payout
  math (rounding down, overflow), settle/cancel/no-winner, settle-vs-cancel race, daily reward (bounds, parallel claims,
  Türkiye midnight, no second claim after a tournament reset), tournament close (blocking, two admins, stale and expired
  confirmations, frozen podium, fresh 1000 wallets, announcement retry from the snapshot), leaderboards (tie order,
  isolation, eligibility), card-button authorization (creator lost role,
  wrong message/channel, unauthorized clicks without side effects), parallel lock/settle/cancel, no coin reset path,
  deleted cards (replacement management card), failing cards, restart, module disable/enable, privacy export/delete,
  health lines.
- Creation form (🔮 Öngörü Oluştur): Başlık, Seçenekler ve oranlar, Kilitlenme tarihi, Kilitlenme saati, Sonuç kuralı;
  short end-user hints, limits only in validation messages.
- **VERIFIED_LIVE (technical only)**: deploy with the additive migration and clean start, guild command registration of
  `/ongoru`. **NOT VERIFIED_LIVE**: every member interaction in Discord (both modals, the select, the card buttons, edits,
  the announcement).
- Terminal card retention + weekly leaderboard (PR #49, merged `3c86d63`, deployed 2026-10-02):
  settled/cancelled cards are removed from the channel 12 h after the settlement/cancellation commit (only the Discord
  message; history kept; never replaced), and the active tournament's leaderboard is posted once a week to the commands
  channel (default Sunday 20:00 Europe/Istanbul, 12 h catch-up, Top 10, nothing for an empty board) through the outbox;
  additive migration `PredictionsCardRetentionWeeklyBoard`. **IMPLEMENTED / TESTED_OFFLINE** (fake clock, real SQLite,
  fake Discord). Deployed: migration applied, clean start; the first cleanup pass closed two old cancelled cards whose
  messages were already gone (404). **NOT VERIFIED_LIVE**: a real card deletion, the first weekly post (first slot
  Sunday 04.10.2026 20:00 TR).
- Leaderboard V2 (PR #50, merged `5be2e07`, deployed 2026-10-02; command sync: nothing to change): only members with
  at least one settled own entry in the active tournament are ranked (creating, open/locked, withdrawn or refunded entries
  and daily rewards never count); coins = live wealth (available + principal in unsettled entries); Top 10 per board;
  `/ongoru liderlik` adds a private note with the asking member's own rank on each board where they are outside the Top 10
  (counted in SQLite with the board orders) or "not ranked yet"; the weekly post uses the same boards without personal notes.
  Ending a tournament is a separate rule (nothing unresolved, no pending stake, some activity): an empty leaderboard
  (e.g. every prediction cancelled) never blocks it; participants = members with an entry. No schema change.
  **IMPLEMENTED / TESTED_OFFLINE**, deployed with a clean start. **NOT VERIFIED_LIVE**: the private personal-rank note in
  Discord.
- Settlement announcement + settling with the creator role (PR #52, merged `5486266`, deployed 2026-10-02; command sync:
  nothing to change): any holder of the creator role (or Administrator/owner) may settle any prediction, automatic ones included; lock
  and cancel are unchanged. A settled prediction posts a public result announcement to the commands channel (winners'
  net gains, total payout, pings only for the listed winners, "nobody won", up to 5 parts of 15 winners), staged with the
  settlement in one transaction. No schema change. **IMPLEMENTED / TESTED_OFFLINE**, deployed with a clean start.
  **NOT VERIFIED_LIVE**: a real announcement in Discord (winner pings, multi-part messages).

## TSQ Öngörü daily reward 80–200, public announcement (2026-10-26, branch `fix/f1-delay-daily-reward-summary`)

- `Predictions:DailyMinCoins` / `DailyMaxCoins` default 80 / 200 (was 10 / 100; both ends included, same secure RNG). Old
  claims and ledger rows are unchanged. A new claim is announced with one public bot message in the commands channel (name
  as untrusted text, no pings, never retried); repeats, the wrong channel, a disabled module and the ceiling stay private; a
  failed announcement is reported privately after the coins were committed (no second credit). TESTED_OFFLINE only; the
  public line needs the bot's Send Messages permission in the commands channel (NOT_VERIFIED live).

## TSQ Öngörü automatic football (PR #40 merged `82b98d2`, deployed 2026-09-30; `Mode=Live` in production)

- Opens fixed-odds predictions for Galatasaray / Fenerbahçe / Beşiktaş matches of five allow-listed competitions on the
  match day (09:00 Türkiye time, or 2 h before an early kickoff — superseded, see "publish 24 h before kickoff" below),
  locks 2 min before the planned kickoff; results stay
  manual. The Odds API (h2h, eu, decimal; one call per competition per due batch), modes Disabled (default) / Observe /
  Live; tables `prediction_auto_event`, `prediction_auto_provider`, column `prediction.Origin` (migration
  `PredictionsAutoFootball`, additive). CLI `predictions football-check` (read-only). Docs: docs/predictions/AUTO_FOOTBALL.md.
- **IMPLEMENTED / TESTED_OFFLINE** (synthetic provider data, real SQLite): schedule and late start, club matching, derby,
  odds selection/conversion/freshness, bounded attempts across restarts, quota reserve/unknown usage/429/401/5xx, one
  match = one prediction (two processes, restart, new tournament, cancelled card), tournament race, uncertain delivery,
  late/stopped post, schedule change and vanished match after publishing, admin-only management, no wallet/eligibility,
  key redaction.
- **PROVIDER_VERIFIED_READ_ONLY** (2026-09-30, local read-only check, 3 credits): catalog, events and h2h odds for
  Galatasaray / Fenerbahçe / Beşiktaş in Süper Lig, Champions League and Europa League; exact club names, correct
  home/away, complete fresh 1-X-2 sets. NOT_OBSERVED: h2h regular-time semantics, live/postponed data, error responses.
  (At that check nothing was deployed yet.)
- Türkiye men's senior national team added as the fourth target (national competitions: Nations League, Euro
  qualification, Euro, World Cup qualifiers Europe, World Cup; outrights and friendlies excluded). Observed read-only with
  the rotated key (2026-09-30, 1 credit): Nations League in season, provider name "Turkey", Belgium – Turkey on
  02.10.2026 21:45 TR with a complete fresh h2h set.
- Narrow market-rule approval: only `pinnacle` (Pinnacle betting rules, Soccer rule 1: regular 90 minutes plus added
  time), only The Odds API's pre-match h2h 1-X-2 of men's senior teams in the allow-listed competitions; 1xBet and others
  stay unapproved and are never a fallback. Read-only re-check (2026-09-30, 1 credit): Belgium – Turkey Pinnacle set
  ACCEPTED, card preview "Belçika - Türkiye". Italy – Türkiye (05.10, official fixture) is not yet listed by the provider
  (COVERAGE_INCOMPLETE). Observations refused only for the missing rule are judged again (attempts kept, old odds not
  reused).
- Production (2026-09-30): PR #40 merged and deployed, Railway variables `Mode=Live` and the API key (value never shown);
  first discovery logged (catalog + in-season lists, free calls). PR #48 orders the publishing sync batch.
- Publish 24 h before kickoff (PR #68, merged `a0adf24`; deployed 2026-10-08 15:40Z with PR #69): a card opens
  `PublishBeforeKickoffHours` (default 24) before the planned kickoff instead of 09:00 on the match day — pure UTC durations,
  no calendar day; a match first listed later opens at once while at least 15 min remain; 4 odds attempts halve the time
  left (about 24/12/6/3 h before kickoff); rows planned under the old rule and not tried yet are replanned; lock (2 min)
  unchanged; `PublishLocalTime`/`EarlyPublishLeadMinutes` removed. No schema change. **IMPLEMENTED / TESTED_OFFLINE**.
  Deployed: clean start, first discovery under the new rule at 15:51Z (free calls only, no early odds call).
  **NOT VERIFIED_LIVE**: the first card opened 24 h before its kickoff.
- Build fix (PR #69, merged `294e9e6`, 2026-10-08): the Railway build failed on five new advisories for
  SixLabors.ImageSharp 3.1.12 (fixed only in 4.1.2, which needs a license key). TSQ Quote now decodes avatars with the PNG,
  JPEG, WebP and GIF decoders only, and exactly those five advisories are suppressed with their reasons (SECURITY.md); NuGet
  audit stays on. Owner decision.
- Build fix (2026-10-28): GHSA-v76p-62qx-wwq2 (TIFF decoder, high) failed restore on main `35d5f56`
  as well. The package version was kept: 3.2.0 fixes it but enforces a license key. This advisory alone is suppressed, only in
  Quote, Bot and Tests, on the basis that TSQ Quote's only decoder configuration excludes TIFF (SECURITY.md, with test
  references and re-evaluation triggers). Owner decision. Not a fix; NuGet audit stays on.
- First automatic card (log, 2026-10-02 06:00Z = 09:00 TR): one paid odds call (`x-requests-remaining=499` after the
  monthly renewal), `auto_football_published` prediction #4 (Belgium – Türkiye, lock 21:43 TR). The card's content in
  Discord, entries on it and the manual settlement are **NOT VERIFIED_LIVE** (no owner observation yet).

## TSQ Haber — Aurora · HLTV (new, 2026-09-30, branch `feat/aurora-hltv-news`)

- **IMPLEMENTED / TESTED_OFFLINE:** official HLTV RSS reader (hardened XML, no redirects, bounded body, 304/403/429/5xx/
  timeout classification), Aurora matcher (team names, look-alike exclusions, current players in the headline, stale
  roster), Liquipedia roster sync, baseline, per-guild dedup by article id, silent edit on corrections, dry-run separation,
  pause/resume, channel change, 6 h / 3-card catch-up, retention with watermark, module gate, persisted backoff, atomic
  rounds, reconciliation of ambiguous sends, `/news-admin`, `news check` CLI.
- **Real source (local network, 2026-09-30):** feed read and parsed (10/10 items, ttl 60, no ETag/Last-Modified, no team
  tags); Liquipedia roster read (5 players). No Aurora item was in the feed, so matching is not verified on a real item.
- **NOT_VERIFIED:** Railway-network access, an RSS-specific usage permission in HLTV's terms, HLTV team id 11861, a live card.
- Off by default (`News:Mode=Off`); merge, deploy, command sync, channel and live posting await the owner's approval.

## TSQ Letterboxd (new, 2026-10-29, branch `feat/letterboxd`, committed locally — not pushed, no PR, not deployed)

- **IMPLEMENTED / TESTED_OFFLINE:** member RSS reader (hardened XML, no redirects/cookies, bounded body, every failure class
  kept apart incl. 200 HTML challenge pages), entry identity = viewing id (watch → review keeps it), cards for reviews,
  rated entries and rewatches (also unrated + unreviewed), no card for an unrated first watch, one card per entry,
  silent edits for rating/rewatch/review changes, first card when a card-less entry gains a review/rating/rewatch,
  member-action vs metadata changes, baseline, mode activation persisted before the first request (entries dated after
  it are never swallowed by a late first read), identity-conflict rejection, stale-source vs potential-gap warnings,
  pause/resume, channel and account checks at delivery, atomic rounds, retention with
  watermark, `/tsq-admin modul:letterboxd`, `letterboxd check` CLI.
- **Real source (local network, 2026-10-29):** feed read and parsed by the .NET client (50/50 entries; World War Z = unrated,
  unreviewed rewatch); the official API access page (read) points to the profile RSS of "diary entries, reviews and lists"
  and grants no API access to personal projects. Railway network, a live card and the watch → review transition are
  **NOT_VERIFIED**.
- **BLOCKED:** standalone ratings and their changes (not in the feed; API not available to personal projects; HTML
  pages not permitted by the Terms of Use). The requested scope is therefore **not complete**.
- **Gate:** `scripts/Test.ps1 -Repeat 3` — 4187/4187 in all three runs, 0 warnings, format and manifest clean, on the
  working tree that held this module together with the Sor test fix `92ccc2e` (the two commits were not gated separately).
  An earlier run 3 had failed once on the probabilistic Sor session-id assertion that `92ccc2e` replaces.
- RSS scope ready; the full requested scope is **PARTIAL** (standalone ratings blocked).
- Off by default (`Letterboxd:Mode=Off`); push, PR, merge, deploy, channel setting and live posting await the owner's approval.

## TSQ Bot Updates — game update notifications (new, 2026-10-05, branch `feat/updates-module`)

- **IMPLEMENTED / TESTED_OFFLINE:** generic game-update module (game definition + provider + classifier), Steam news
  provider (fixed public endpoint, no key, no redirects, bounded and validated JSON, every failure class kept apart),
  conservative Counter-Strike 2 classifier, baseline, per-guild dedup by post id, silent edit on corrections, dry-run
  separation, mode-change windows (nothing seen under DryRun or published while Off is posted live), pause/resume,
  channel and game changes, 24 h / 3-card catch-up, retention with a publication-time watermark, module gate, persisted
  backoff, source cache lifetime, atomic rounds, `/tsq-admin modul:updates`, `updates check` CLI. Additive migration
  `UpdatesModule` (five `updates_*` tables).
- **Real source (local network, 2026-10-05):** Steam answer read and parsed (HTTP 200, 20/20 posts usable); classifier
  on the real list: 17 updates, 1 ambiguous, 2 not an update.
- **NOT_VERIFIED:** Railway-network access, a live Discord card (only a real update published after going live can show it).
- Off by default (`Updates:Mode=Off`, no channel, no followed game); merge, deploy, channel, game activation and live
  posting await the owner's approval. Rollout order: [updates/TSQ_UPDATES.md](updates/TSQ_UPDATES.md).

## TSQ Bot Updates — Deadlock (new, 2026-10-05)

- **IMPLEMENTED / TESTED_OFFLINE:** third game of the Updates module through the unchanged pipeline — Deadlock on the
  existing Steam provider (AppID 1422450), with its own deterministic classifier (small patches, gameplay and titled
  updates, named major updates such as "City Never Sleeps", a hero rollout that ships new systems, several heroes added
  at once; single hero reveals never post — all 39 official posts of 2024-10 to 2026-10 are classified as expected) and a
  bounded reader of Valve's patch-notes layout for the card excerpt. The card excerpt is now part of a post's content
  hash, so a change of what a card shows always edits the card (posts without an excerpt hash as before). No migration;
  the slash command manifest is unchanged; `game-enable`, `game-channel`, `preview`, `status`, `games` and `doctor` list
  the game from the catalog.
- **Source decision:** Steam only. The official Changelog forum (forums.playdeadlock.com) answers an automated client
  with a browser check on every request, including its RSS feed — **BLOCKED**; it is not read and the check is not
  worked around. Fixes Valve posts there only as replies, without a Steam announcement, are therefore not seen.
- **Real source (local network, 2026-10-05, read-only):** `updates check --game deadlock` — 20/20 posts usable; 17
  updates, 1 ambiguous, 2 not an update.
- **NOT_VERIFIED live:** the game is registered but no guild follows it until an admin enables it
  (`/tsq-admin modul:updates islem:game-enable`); a real card is not verified.

## TSQ Bot Updates — a channel per game (new, 2026-10-05)

- **IMPLEMENTED / TESTED_OFFLINE:** `/tsq-admin modul:updates islem:game-channel` gives one followed game its own channel;
  a game without one keeps posting to the guild's Updates channel (Counter-Strike 2 is unchanged unless an admin says
  otherwise). A channel change never posts an update again, corrections only edit the card in the game's current
  channel, a card still queued for a former channel is cancelled, and `doctor` checks every game channel's permissions.
  Additive migration `UpdatesGameChannel` (three nullable columns on `updates_subscription`). The slash command
  manifest is unchanged (operations are suggested, not registered).

## TSQ Bot Updates — measured Codex resets; database write stalls (2026-12-27)

- **IMPLEMENTED / TESTED_OFFLINE:** Codex resets that codex-reset.com measured on its own accounts are announced at once
  ("Reset tespit edildi", measured time, linked credit) instead of only when an announcement lists them. A measurement is matched to
  announcements by time (12 h; real resets are at least 23.8 h apart, their announcements within 51 minutes): one reset
  stays one card, which the announcement edits (also checked on 600 made-up weeks with late rows, gaps and moved posts). The source is only asked while Codex is followed; without it, or without
  the two others, the rest goes on. Details: [updates/AI_RESETS.md](updates/AI_RESETS.md).
- **Database:** after a stall in which other writers got "database is locked", every write over two seconds is logged with
  its tables and where the time went (waiting, holding, commit; no values), also a transaction that is given up; the minutely LFG expiry only reads when nothing
  is due; TSQ Live applies what the platforms answered before it stores their health, in one commit instead of two, and a
  health row that cannot be stored no longer costs the round.
- No migration, no new option, slash command manifest unchanged. **Real source (local network, read-only):** 11 measured
  resets read, the one of 2026-12-26 22:33 UTC is the only new event.

## TSQ Bot Updates — AI limit resets: Codex, Claude, Antigravity (2026-12-26)

- **IMPLEMENTED / TESTED_OFFLINE, live since 2026-12-26:** three entries of the Updates module (`codex-limits`,
  `claude-limits`, `antigravity`) through the existing poller, planner, outbox and delivery policy; one provider
  (`ai-resets`) reads two independent compilers, reset-tracker.com and claude-resets.com. Two GETs per five-minute round for
  all products and guilds together (three with announcements). Identity is the original post id; rows of the two sources are
  joined only by a proven relation. The card says no more than was announced (announced / rolling out / most accounts /
  done / banked reset) and is edited silently as it progresses. Planned resets and temporary increases are options, off by
  default (`Updates:AiResets`).
- Always posted to a channel of their own: cannot be turned on without one, never fall back to the common Updates channel.
- Shared changes: a delivery policy may render the message again at send time (`DeliveryDecision.Replace`); `ProviderHttp`
  supports conditional requests and reports the declared cache lifetime. Additive migration `UpdatesNotices` (two columns,
  no data conversion). `islem:doctor` answers in several messages when one is too short, checks the chosen channel of a
  product that is still off, and `/bot status` joins the lines of one component instead of cutting others off. Slash command
  manifest unchanged; the four games are unchanged.
- **Real sources (local network, 2026-12-26, read-only):** HTTP 200 for all three, both sources usable.
- **NOT_VERIFIED:** the X profiles of four staff accounts (HTTP 402, not
  bypassed). Details, evidence and setup steps: [updates/AI_RESETS.md](updates/AI_RESETS.md).

## TSQ Bot Updates — recovery may post a named post from before the game was turned on (2026-12-14)

- `Updates:Recovery:AllowBeforeWindow` (default false, needs `Items`): the named posts may have been published before the
  guild turned the game on — so the latest Path of Exile 2 patch can be shared right after the game was enabled. Still
  exactly the named posts, once, to the game's channel, with the normal delivery records.

## TSQ Bot Updates — Path of Exile 2 (2026-12-14)

- **IMPLEMENTED / TESTED_OFFLINE (not committed, not deployed):** fourth game of the Updates module, `poe2`, through the
  unchanged pipeline, read from All Patch Notes' published RSS feed (`allpatchnotes`; an independent index of GGG's patch
  notes — the card names "All Patch Notes" as the source, never as GGG). One feed GET per round, every 15 minutes
  (`Updates:AllPatchNotes:PollIntervalMinutes`). Hardened XML (no DTD, no resolver, bounded), links only of the game's
  pages at allpatchnotes.com, identity = SHA-256 of the GUID (64 hex), title-only classifier (hotfix / patch notes /
  content update; marketing, restart and maintenance never post; anything else ambiguous). The feed's AI-written
  description is never read. Card says patch notes were published (provider sentence `CardLineKey`), no excerpt.
  `ProviderHttp` gained a narrow XML path; the JSON path is unchanged. No migration; slash command manifest unchanged.
- **Real source (local network, 2026-12-14, read-only):** `updates check --game poe2` — 38 posts usable, 34 updates,
  4 restart/maintenance, 0 ambiguous.
- **Not performed:** commit, push, PR, merge, deploy, Railway change, production DB write, live Discord send. The target
  channel 1402912090540347513 is NOT in code; setup steps are in docs/updates/TSQ_UPDATES.md ("Hedef kanal kurulumu").

## TSQ Bot Updates — WoW Forever: newest hotfix replies of a long thread (2026-12-12)

- **Root cause (proven against the forum):** no WoW card after 2026-12-09 01:21Z (2403040:21). Blizzard posted December 9,
  10 and 11 as #22–#24, but the forum's `tracked_posts` in a thread answer is not the full list — only the first Blizzard
  post, those among the posts the answer carries and the next one after them; the first answer of the 24-post thread named
  Blizzard posts only up to #21, so the newest replies were never requested.
- **Fix:** a thread longer than its first answer is also read at its end (skipped when the request for the newest named
  Blizzard post already reaches the end), and the markers of every answer are combined; still at most 3 requests per
  thread. Read-only check against the real forum finds 2403040:22/23/24 as hotfix updates. CS2 and Deadlock were checked
  too: their Steam feeds have no update after 2026-12-09 (CS2 last 11-23, Deadlock last 11-30; the 12-08 and 12-10 posts
  are a Major announcement and holiday greetings).

## TSQ Bot Updates — World of Warcraft: Forever after release (2026-11-10)

- **Root cause (proven from logs and the forum):** after WoW: Forever left beta the bot still read the beta category 349 and
  the beta Development Notes thread 2360696 (shipped `appsettings.json`; no Railway override). Blizzard now posts its
  hotfixes in thread 2403040 (category 352, one reply per day) and its own announcements in category 347. The last WoW card
  was 2360696:10 on 2026-11-04; later rounds produced no new notification candidate (no new thread in 349, no new Blizzard
  post in 2360696). Even with the right source, untyped titles
  ("Dungeon Enemy XP Increased") were ruled out before their text was read, and hotfix replies outside a watched thread
  stayed ambiguous.
- **IMPLEMENTED / TESTED_OFFLINE (not deployed):** the WoW source is now a small category allowlist (`ForumCategoryIds`,
  default 352 + 347, canonical order) with the hotfix thread watched; a thread counts only in its own category (a parent
  such as 346 does not stand for its subcategories); pinned threads never end a list early; per-category page bound and
  reach in the round detail; "no watched thread usable" is partial, not healthy; a request budget counted while the round
  runs. Running hotfix thread: the opening post stands for the day it was published with (its oldest day, only while that
  is provable — otherwise it is left out, never re-dated), each reply for its day, the day is part of the title, the time
  is the forum's `created_at`; a day only in the opening post is reported, not posted. Classifier:
  "Incoming/Upcoming/Planned" titles are planned changes; an untyped Blizzard title is read in full and is an update only
  when Blizzard says a change was applied ("we deployed a hotfix that …", "we've adjusted …"). Card outbox key is
  `blizzard:wow-forever:<post>` (stable across category changes; beta cards keyed `blizzard:349:…` freeze). The release
  move is a source transition at startup (nothing old is posted, nothing new is lost). New explicit `Updates:Recovery`
  (preview by default, a proposal is only ever previewed; apply needs a fixed `Items` list of at most `MaxCards` and stages
  exactly those posts once with the normal delivery records). Status/doctor show the effective source scope and the recovery plan; `updates check
  --threads` reads named threads like followed ones. No migration; command manifest unchanged.
- **Real source (local network, 2026-11-10, read-only):** `updates check --game wow-forever` finds 2403040:1/4/5 as hotfix
  updates with their days; with `--threads 2406595,2408781,2404092` the Dungeon XP and PvP posts are `applied_change`
  updates and Class Tuning is `planned_change`. **Locally, with a production-like state** (reconstructed from the logs in
  a local test database, run against the real forum — not the production database): the move posts nothing old; the
  recovery proposal is 2403040:5 (November 9, 2026) to the game's channel, one card; the preview writes nothing.
- **Not verified with the real production records:** subscription window, effective channel, mode/pause/module and the
  delivery/outbox state of the five recovery candidates (2403040:1, :4, :5, 2406595:1, 2408781:1) were not read — no
  approved read-only path. This blocks the recovery apply decision (preview in production first), not the commit.
- **Not performed:** commit, push, PR, merge, deploy, Railway variable change, Discord sync, production DB write, real
  Discord send, recovery apply. The live problem persists until this is deployed (rollout plan in the session report and
  docs/updates/TSQ_UPDATES.md "Kurtarma").

## TSQ Bot Updates — World of Warcraft: Forever source (new, 2026-10-05)

- **IMPLEMENTED / TESTED_OFFLINE:** second game of the Updates module through the unchanged pipeline — Blizzard forum
  provider (watched Development Notes thread + new Blizzard threads of the Forever category, Blizzard posts only by the
  forum's own tracked-post markers, robots-allowed JSON paths only), bounded HTML reader, sections and version/build,
  deterministic classifier (development notes, client update, patch notes, hotfix; known issues, maintenance, marketing,
  other WoW versions and player posts never post), card excerpt, provider-specific poll interval, bounded following of
  verified update threads (7 days after the last verified update, at most 5 threads, derived from the stored posts), and
  an explicit source move when the forum category changes (posts published before the move are history, later ones are
  new — no second first-answer baseline). Reliability hardening: an unreadable followed or new thread no longer fails the
  round (HTTP 429 still does), the list is read back to the last complete round after an outage (capped by
  `CatchUpHours`, bounded by `MaxListPages`), Blizzard posts between a long thread's first posts and its newest one are
  read within three requests per thread, the watched thread takes no follow place, and no valid setting allows more than
  50 forum requests in a round. Additive migration `UpdatesItemHighlights` (one nullable column).
  Counter-Strike 2 behaviour and card are unchanged; the game operations of `/tsq-admin modul:updates` now always open
  the game picker.
- **Real source (local network, 2026-10-05, read-only):** forum answers read and parsed; `updates check --game
  wow-forever` classifies the two Development Notes posts as updates.
- **Not implemented:** Battle.net/CDN build watcher (a build number alone is not an update; follow-up).
- **NOT_VERIFIED live:** the game is registered but no guild follows it until an admin enables it
  (`/tsq-admin modul:updates islem:game-enable`); until then the forum is never requested. Forum access from the hosting
  network and a real card are not verified.

## One admin command: `/tsq-admin` (2026-09-30)

- PR #46 (merged, deployed, registered 2026-09-30) put the seven `/<module>-admin` commands under one root as subcommand
  groups; the menu still listed every path. Branch `fix/tsq-admin-flat` replaces that with ONE flat command without
  subcommands: `/tsq-admin modul:<module> islem:<operation> [kanal] [uye] [rol] [tarih]`, module and operation autocompleted,
  multi-field settings in private forms. 47 operations, same services and server-side authorization; no data/config migration.
  Old → new table: [COMMANDS_AND_PERMISSIONS.md](COMMANDS_AND_PERMISSIONS.md).
- **IMPLEMENTED / TESTED_OFFLINE** (flat): payload shape (0 subcommands, 0 groups), completeness, autocomplete, validation,
  operations run against the real services, form safety, sync plan (one update of the existing `/tsq-admin`).
- **NOT VERIFIED_LIVE** (flat): not pushed, deployed or synced; the Discord menu, autocomplete and forms in the real client are
  unchecked. The seven old roots are still registered (cleanup pending, separate approval). Entries above that name
  `/<module>-admin` describe the command as it was then.

## What has been verified against real Discord / real APIs

- Gateway connection, guild-only slash commands, minimum permissions, no privileged intents.
- Single-server restriction enforced server-side (other servers get a short refusal).
- PandaScore live data: team search, admin team filters, match reminders, time-change edits, "match started" and
  result cards; no duplicates after re-scans or restarts.
- Persistence across container restarts; in-app daily database backups.
- All card types rendered in Discord (including spoiler, postponed, cancelled and forfeit variants). A changed start
  time edits the existing reminder (verified live 2026-09-25); the former separate "time changed" card was removed on
  2026-09-26 by owner decision.

## Covered by automated tests only (not yet observed live)

- Postponed / cancelled / early-start transitions with real provider data.
- Admin vs. regular member separation with a second real account, self-service role grant/removal.
- Crash recovery, rate limiting, ambiguous delivery.
- Valve VRS live fetch; automatic HLTV links from Liquipedia (LiquipediaDB with a key, otherwise the free MediaWiki API —
  its page format was checked once against a real page on 2026-09-26; no link has been observed on a live card yet).

## Known limitations

- PandaScore offers no public match page; a "Maç Sayfası" link appears only when a verified link is available.
- Liquipedia enrichment is optional and disabled without an approved key.
- No DM commands or DM notifications (by design).
- Policies in [policies/](policies/) are drafts, not legal advice.
- Shared reply helper (maintenance, not started): after a defer, `ToroInteractionModule.SendAsync` completes the original
  response with `FollowupAsync`. Discord documents that the first followup after `DEFERRED_CHANNEL_MESSAGE_WITH_SOURCE` edits
  the loading message for backwards compatibility and marks that behaviour **deprecated**; the recommended route is Edit
  Original Interaction Response. Moving the shared helper (all modules, Currency included) is a separate infrastructure task;
  no module was changed for it.

## Not planned yet

Public multi-server launch and global commands, news notifications, BOT Greg "stars", HLTV as a data provider.
