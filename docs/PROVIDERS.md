# Esports data providers — capabilities, terms, status

> Formula 1 providers (Jolpica F1 for schedule/standings, OpenF1 for live lifecycle/results) — verified contracts, limits,
> usage terms and production limitations — are documented in [FORMULA1.md](FORMULA1.md).
>
> Volleyball (Türkiye women's senior national team only): **FIVB VIS** is the provider — real 2026 data verified,
> API-Sports Free refused the 2026 season, CEV/TVF are HTML only. Research, evidence and decision:
> [volleyball/PROVIDER_RESEARCH.md](volleyball/PROVIDER_RESEARCH.md).
>
> TSQ Live (Twitch + Kick streams): official Twitch Helix (`streams`, `users`, app token) and Kick Public API
> (`channels`, `users`, app token) reconciliation; EventSub/webhooks are deferred for V1 (the current deployment exposes no HTTP
> callback endpoint — not a Railway limitation; EventSub WebSocket subscriptions require a user access token and V1 avoids a
> refresh-token lifecycle for TSQ Live). Contracts and limits: [live/TSQ_LIVE.md](live/TSQ_LIVE.md).
>
> TSQ Döviz & Altın (USD/TRY, EUR/TRY, gram gold): Altınkaynak public JSON service (primary), TCMB `today.xml` daily indicative
> rates (USD/EUR fallback) and Trunçgil Finance v4 (gram gold fallback) — public, no API key, fetched on demand only.
> Contract (checked live 2026-09-28), fallback order and cache: [currency/TSQ_CURRENCY.md](currency/TSQ_CURRENCY.md).

Research dates: Liquipedia/Valve 2026-09-24 (Liquipedia terms re-checked 2026-09-25), PandaScore 2026-09-25. Labels: **VERIFIED** (read at the primary/official source), **VERIFIED (archive)**
(official page read via Web Archive because the live page was behind a bot challenge), **VERIFIED (3rd-party)**
(read in public third-party code/copies), **INFERRED**, **NOT_VERIFIED**.

## Current status

| Provider | Role | Mode today | Live access | Status |
|---|---|---|---|---|
| **PandaScore** (REST API) | **Default match provider** (`Esports:Provider:Name=PandaScore`) | Fixture in the running test bot; live **read** checked with `esports provider-check` | Owner's free-plan token configured (user-secrets, 2026-09-25) | Live **read** **VERIFIED_LIVE** (2026-09-25); live notifications not enabled yet / **TESTED_OFFLINE** (lifecycle transitions, error types) |
| Liquipedia (LiquipediaDB API v3) | **Optional** HLTV-link enrichment; **legacy / optional** match provider (only when selected) | Fixture | Requires an **approved API key** — none configured; free access applied for only after the repo is public at release | **BLOCKED/OPTIONAL** (live) / **TESTED_OFFLINE** |
| Valve Regional Standings (GitHub) | Rankings (VRS), independent of the match provider | Fixture | Public, no key | **TESTED_OFFLINE**; live fetch **NOT_RUN** |
| Liquipedia (MediaWiki API) | **Automatic fallback** HLTV-link source while LiquipediaDB is not usable | — | Free, no key; terms: ≤ 1 request / 2 s, contact User-Agent, gzip, API only | **TESTED_OFFLINE**; one real page read 2026-09-26 (feasibility) |
| The Odds API (v4) | TSQ Öngörü automatic football odds (Galatasaray / Fenerbahçe / Beşiktaş / Türkiye men's national team; h2h, eu, decimal) — docs/predictions/AUTO_FOOTBALL.md | Disabled by default | Free plan (500 credits/month); owner's key in local user-secrets (2026-09-30) | **TESTED_OFFLINE**; live **read** **PROVIDER_VERIFIED_READ_ONLY** 2026-09-30 for all four targets; market rule approved for **pinnacle only** (Soccer rule 1; onexbet unapproved); coverage incomplete (Italy – Türkiye 05.10 not yet listed) — docs/predictions/PROVIDER_VERIFICATION.md |
| HLTV | **Not a match data provider.** Preferred *external match page* when a verified URL exists | — | No authorized access; **scraping prohibited by design** | Link policy **TESTED_OFFLINE**; data integration **DEFERRED** |
| HLTV RSS (`https://www.hltv.org/rss/news`) | TSQ Haber only: headline, link and publication time of news about Aurora's main CS2 team — [news/TSQ_NEWS.md](news/TSQ_NEWS.md) | `News:Mode=Off` | Official public RSS feed; ToS allows personal limited use and forbids data mining/scraping — an RSS-specific permission could **not** be verified | Read + parse **VERIFIED** locally 2026-09-30 (10 items, ttl 60, no ETag/Last-Modified, no team tags); Railway network **NOT_VERIFIED**; live posting **off** (owner decision) |
| Letterboxd member RSS (`https://letterboxd.com/<username>/rss/`) | TSQ Letterboxd only: the followed member's diary entries and reviews (rating of the entry, rewatch flag, watched date, bounded review excerpt, link, poster) — [letterboxd/TSQ_LETTERBOXD.md](letterboxd/TSQ_LETTERBOXD.md) | `Letterboxd:Mode=Off` | Official public RSS feed, no key. Letterboxd's own API access page points to it ("every member profile has an RSS feed of new diary entries, reviews and lists") and its help page describes auto-publishing via RSS (help page not readable from here: challenge) — a documented use, but no permission to crawl HTML (Terms 6.11) and no TSQ-specific approval; the API is by approval only (not for personal projects); HTML pages are never read. Standalone ratings: **no permitted source (BLOCKED)** | Read + parse **VERIFIED** locally 2026-10-29 with the .NET client (50/50 entries, no ETag/Last-Modified/ttl, `Cache-Control: no-store`); Railway network **NOT_VERIFIED**; live posting **off** (owner decision) |
| Steam Web API (`ISteamNews/GetNewsForApp/v2`, public) | TSQ Bot Updates only: title, link and publication time of a followed game's official announcements (Counter-Strike 2, AppID 730; Deadlock, AppID 1422450) — [updates/TSQ_UPDATES.md](updates/TSQ_UPDATES.md) | `Updates:Mode=Off` | Public method, **no API key** (the publisher-only `GetNewsForAppAuthed` is never called); Steam Web API Terms of Use: 100,000 calls/day | Read + parse + classification **VERIFIED** locally 2026-10-05 (20/20 posts usable, answer cached ~60 min by the source, `patchnotes` tag present); Railway network **NOT_VERIFIED**; live posting **off** (owner decision) |
| Blizzard forum, World of Warcraft (Discourse JSON, public) | TSQ Bot Updates only: Blizzard's own posts about World of Warcraft: Forever (Development Notes, Client Updates, patch notes, hotfixes) — title, version/build, a short excerpt and the link — [updates/TSQ_UPDATES.md](updates/TSQ_UPDATES.md) | `Updates:Mode=Off`; game off per guild | Public JSON, no key, no login; only paths the forum's robots.txt allows (`/latest.json?category=`, `/t/<id>.json`) — the Blizzard tracker group feed lies under a disallowed prefix and is **not** requested; a permission in Blizzard's forum terms for this use was **not** verified | Beta source (349 + 2360696) live since 2026-10-05, Railway access VERIFIED; silent since the release (last card 2026-11-04). Released game's source (categories 352 + 347, hotfix thread 2403040) read + parse + classification **VERIFIED** locally 2026-11-10 (`updates check --game wow-forever`); not deployed yet |
| All Patch Notes RSS, Path of Exile 2 (independent index, public) | TSQ Bot Updates only: Path of Exile 2 patch notes — title, the All Patch Notes page link, publication time; the AI-written description is never read — [updates/TSQ_UPDATES.md](updates/TSQ_UPDATES.md) | `Updates:Mode=Off`; game off per guild | Public RSS, no key, no login; only `https://allpatchnotes.com/g/path-of-exile-2/feed.xml` (robots.txt allows `/g/`; `/api/`, `/auth/` disallowed); not GGG's own feed; terms for this use **NOT_VERIFIED** | Read + parse + classification **VERIFIED** locally 2026-12-14 (`updates check --game poe2`: 38 posts, 34 updates, 4 restart/maintenance); Railway network **NOT_VERIFIED**; not deployed |
| reset-tracker.com + claude-resets.com (independent compilers, public JSON) | TSQ Bot Updates only: limit resets of OpenAI Codex, Anthropic Claude and Google Antigravity — kind, stage, plans, deadline, link to the original announcement — [updates/AI_RESETS.md](updates/AI_RESETS.md) | `Updates:Mode=Off`; each product off per guild | Public JSON, no key, no login; three fixed addresses; links inside the data are never requested. claude-resets.com: CC BY 4.0 with credit, `no-store`; reset-tracker.com: no separate licence text (facts only, `summary` not copied), `ETag` used. Not affiliated with the vendors; X is not read | Read + parse + classification **VERIFIED** locally 2026-12-26 (`updates check --game codex-limits\|claude-limits\|antigravity`); live since 2026-12-26 |
| codex-reset.com (independent monitor, public JSON) | TSQ Bot Updates only: when the limits of OpenAI Codex were renewed on the accounts it watches — measured time and the link to the related announcement — [updates/AI_RESETS.md](updates/AI_RESETS.md) | Read with the source above, only while Codex is followed | Public JSON, no key, no login; one fixed address (`/api/timeline?group=reset`) every five minutes at most (its limit: one a minute); CC BY 4.0 with a linked credit on every card that shows its data; the marks of a measured row (`observation_result`, `observed_at`) are observed, not documented: without them the source is reported as unusable. Not affiliated with OpenAI | Read + parse + matching **VERIFIED** locally 2026-12-27 (`updates check --game codex-limits`: 11 measured resets) |

A failing live provider **never** falls back to fixture data: the fixture handler is only wired in Fixture mode
(`src/ToroSquad.Modules.Esports/EsportsModule.cs`).

## PandaScore (REST API) — default

All facts below were read on 2026-09-25 at developers.pandascore.co (docs pages + OpenAPI definitions) and pandascore.co
(pricing, terms). Labels as above.

- **Endpoints** (VERIFIED): CS2 uses the legacy `/csgo/` prefix. TSQ Bot calls `GET /csgo/matches?range[scheduled_at]=FROM,TO&sort=scheduled_at`
  (one query returns every status in the window) and `GET /csgo/tournaments?range[begin_at]=…` for events. Both are marked
  "available to all customers". (`/csgo/matches/{id}` needs a historical plan — not used.)
- **Auth** (VERIFIED): token as `Authorization: Bearer <token>` header (or `?token=`). TSQ Bot uses the header only, so the
  token never appears in a URL, log or trace. Config: `PandaScore:Token` via user-secrets/env only.
- **Rate limit** (VERIFIED): "Schedules, Results & Context Data" (free) plan **1,000 requests/hour**; paid plans 10,000/h.
  Remaining quota in `X-Rate-Limit-Remaining`. 429 on excess. TSQ Bot budgets **50%** (500/h) with a local token bucket
  that also charges retries; default polling (matches every 5 min, ≤5 pages; events every 6 h) needs ≤ 61 req/h worst case,
  validated at startup.
- **Pagination** (VERIFIED): `page[number]` (from 1) and `page[size]` (default 50, **max 100**); `Link`, `X-Page`,
  `X-Per-Page`, `X-Total` headers. TSQ Bot: size 100, ≤5 pages, stops at a short page or `X-Total`; hitting the page
  limit is reported as **Partial**, never as complete.
- **Errors** (VERIFIED): 400 malformed, 401 missing token, 403 endpoint/field not in plan, 404 not found, 429 limit, 5xx
  server (retry). TSQ Bot: 401/403 → AuthFailed, 429 → QuotaExceeded (+Retry-After), 5xx/timeout → bounded retry then
  TransportError/Timeout, 400/404/malformed/non-array → SchemaError. **None of these is "no matches".**
- **Lifecycle** (VERIFIED, "Matches lifecycle"): `not_started` (`begin_at` = `scheduled_at` for legacy reasons),
  `running` (`begin_at` = actual start), `finished` (`end_at`, `winner_id`), `canceled` (`forfeit=false`: no winner;
  `forfeit=true`: `winner_id` set), `postponed` (new date unknown, `scheduled_at` not updated). Officially
  **rescheduled** matches keep `not_started` with `rescheduled=true`, new `scheduled_at` and `original_scheduled_at`;
  delays caused by a previous match are **not** flagged as rescheduled.
- **Match fields used** (VERIFIED, OpenAPI): id, status, scheduled_at, begin_at, end_at, original_scheduled_at, rescheduled,
  forfeit, draw, match_type (`best_of`/`first_to`/…), number_of_games, winner_id,
  opponents[{type, opponent{id,name,acronym,dark_mode_image_url,image_url}}] (logo fields VERIFIED_LIVE 2026-09-25: most
  teams have `image_url`, fewer `dark_mode_image_url`, both on `cdn-api.pandascore.co`; used only as card thumbnails,
  docs/NOTIFICATIONS.md "Takım logosu"),
  results[{team_id, score}], games[{position,status,winner}], tournament{name,tier}, league{name}, serie{full_name},
  streams_list (not shown in cards). Tiers `s,a,b,c,d,unranked` → TSQ scale 1..5 / none.
- **Public match page**: **none** in the match object (`league.url` is the league website). So PandaScore matches get a
  "Maç Sayfası" only from a verified external link (see HLTV below).
- **Plans** (VERIFIED, pricing page): free plan 0 €, 1K req/h, "no credit card"; stats plans "restricted to non-betting-
  related usage". The official pages conflicted on whether the free plan fills result fields; **resolved by live read
  (VERIFIED_LIVE, 2026-09-25, free-plan token)**: of 32 finished matches in the window all 32 had a winner, 27 a
  series score, 5 were forfeits (winner, no score — as the lifecycle docs describe).
- **Live read check** (2026-09-25, `esports provider-check`, read-only, nothing sent): window −12 h … +48 h → **163 matches**
  in 2 pages (Scheduled 131, Finished 32, none running at 01:23Z), 28 with `rescheduled=true`, 56 with a TBD opponent,
  tiers b/c/d only (3/4/5 = 20/82/61); events 35; `X-Rate-Limit-Remaining` 994 after the check (≈6 requests).
  Note: with no guild filter every one of these matches would be announced — set filters before live notifications.
- **Terms** (VERIFIED, pandascore.co/terms-and-condition): art. 6.4 requires the source line **"Source: PandaScore"** on any
  medium reproducing the data → every card footer says "Kaynak: PandaScore" and `/bot about` lists PandaScore. Raw data
  must not be redistributed as-is and direct API access/URLs must not be given to end users (art. 6.3/6.4) → TSQ Bot shows
  only processed cards, never API URLs or raw JSON.
- **Not used**: WebSockets/live feed (paid), `/incidents` change feed (available on all plans; not needed at current volume —
  one windowed query per poll already sees reschedules/corrections).

## HLTV — link only, never scraped (one narrow RSS exception)

- **Only exception:** TSQ Haber reads the **official RSS news feed** `https://www.hltv.org/rss/news` (one shared request per
  interval, at least the feed's `<ttl>`; no redirects, no cookies, bounded body; 403/429 are honoured and never bypassed).
  It never downloads article, team, player or match pages, never follows the RSS link, never reads OpenGraph or images and
  never uses unofficial HLTV packages. Only the headline, link and publication time are shown, with "Kaynak: HLTV". The
  match-link feature below still makes **no** HLTV request. Details and the unverified terms question: [news/TSQ_NEWS.md](news/TSQ_NEWS.md).

- TSQ Bot **does not** scrape HLTV HTML, bypass Cloudflare, automate a browser, use unofficial scraping libraries, call
  undocumented endpoints, guess match ids or construct HLTV URLs. PandaScore data is never presented as HLTV data.
- A verified HLTV match URL may be the **preferred "Maç Sayfası"** target. HLTV links are **fully automatic** — there is no
  manual operator workflow. They come only from Liquipedia's editor-entered HLTV match id, in this order: (1) LiquipediaDB
  API (approved key), (2) the free Liquipedia **MediaWiki API** while LPDB is not usable (no key or failing), (3) otherwise
  no link and no "Maç Sayfası" field. Validation is syntactic only (`https://www.hltv.org/matches/<id>/<slug>`); the page is
  never fetched.
- Direct HLTV data integration requires authorized access → **DEFERRED**.

### Where legitimate HLTV match links come from (research 2026-09-25)

| Source | HLTV match link? | Access | Status |
|---|---|---|---|
| HLTV itself | — | **No official public API** found; every "HLTV API" found is an unofficial scraper | Not usable (scraping prohibited) |
| **Liquipedia (LPDB match2 `links.hltv`)** | **Yes** — editors enter the HLTV match id; Liquipedia builds `https://www.hltv.org/matches/<id>/match` (VERIFIED: Liquipedia/Lua-Modules `Module:MatchExternalLinks` + `MatchGroup/Input/Custom.getLinks`, commit 23835da, 2026-09-09) and stores it with the match; upstream BOT-Greg-v2 reads `links.hltv["1"]["1"]` (VERIFIED) — this is how BOT Greg's "Matchpage" worked | Approved LPDB API key (see "Access and plans" below: free access only by application, Basic/Premium currently unavailable) | Parser support **TESTED_OFFLINE**; live **BLOCKED/OPTIONAL** (no key) |
| **Liquipedia (MediaWiki API, wikitext)** | **Yes** — the same editor-entered id appears as `|hltv=<id>` in the match templates of tournament pages and `Match:` pages (VERIFIED 2026-09-26: "Stake Ranked/Episode 5/Qualifier", R1M6 Eternal Fire vs WBT → `hltv=2398672`) | Free, no key; `action=query` (search + revisions) only | Automatic fallback, **TESTED_OFFLINE** |
| PandaScore | No HLTV id/URL in the match object (VERIFIED, OpenAPI) | — | Not available |
| GRID | NOT_VERIFIED | All listed plans commercial, custom-priced (grid.gg, 2026-09-25) | Not evaluated further |

With `Esports:Provider:Name=Liquipedia` the cards link to HLTV natively. With **PandaScore** as match provider (the
default), Liquipedia is an **optional enrichment / link source only** (`Esports:HltvLinksFromLiquipedia=true`):
its matches are refreshed every `Esports:LinkPollMinutes` (30) — at most 2 refreshes × ≤5 pages = **≤10 req/h worst case**
(typically 1 page → 2 req/h), far below the 60 req/h LPDB limit — and a PandaScore match gets the HLTV URL only when
**exactly one** distinct valid HLTV URL belongs to a Liquipedia match with the **same two teams** (order-insensitive, VRS
name normalization) starting within `Esports:HltvLinkToleranceMinutes` (90). Zero or several candidates → no link; an
existing link is never replaced; a Liquipedia outage keeps the known links and changes nothing else. The response is
**cached** in memory and in the database (table `esports_provider_state`, key `liquipedia:hltv-links`, with its fetch time): a restart
re-uses it and does not request again before the interval has passed. Implemented and **TESTED_OFFLINE**; live
enrichment is **BLOCKED/OPTIONAL** until an approved LPDB key exists (see "Access and plans").

### MediaWiki API fallback (no LPDB key, 2026-09-26)

While LiquipediaDB is not usable, `LiquipediaWikiLinkSource` looks up links through the free MediaWiki API
(`https://liquipedia.net/counterstrike/api.php`, `Esports:HltvLinksFromWikiApi=true`):

- **Only what is needed:** PandaScore matches with two known teams, at least one of them in a server's team filter, that
  start within `WikiLinkLookaheadHours` (2) or started within `WikiLinkLookbackHours` (12), and have no link yet; at most
  `WikiLinkMaxLookupsPerPoll` (2) per poll.
- **Per lookup:** one CirrusSearch (`insource:"<team A>" insource:"<team B>"`, main + `Match:` namespaces, newest first,
  3 pages) + one `prop=revisions` request for those pages; if the names find nothing, once more with the acronyms.
  Never `action=parse`, never HTML pages, never HLTV.
- **Terms:** ≥ `WikiMinIntervalSeconds` (2.5, validated ≥ 2) between requests, our own hourly cap
  `WikiRequestsPerHour` (60), custom User-Agent with contact (`Esports:Liquipedia:UserAgent`; default names the public
  repository), gzip, results cached.
- **Matching (wrong link is worse than none):** both team templates match the two teams (order-free; normalized name or
  acronym, spaces ignored; the two teams must be distinguishable), the wikitext start (`Month D, YYYY - HH:MM {{Abbr/TZ}}`,
  unambiguous zones only — IST/CST/AST… are rejected) within `HltvLinkToleranceMinutes` (90), and exactly one distinct
  numeric HLTV id. The URL is built deterministically: `https://www.hltv.org/matches/<id>/match`.
- **Cache** (`esports_provider_state` key `liquipedia-wiki:hltv-links`): found links are kept for the match; a miss is
  re-checked after `WikiLinkRecheckMinutes` (30), doubling up to `WikiLinkMaxRecheckMinutes` (240) — never permanent,
  editors may add the id later. Entries are pruned 3 days after the match. A restart reuses the cache (no extra requests).
- **Failure isolation:** timeout, 429 (pauses all lookups until Retry-After), 5xx, malformed JSON/wikitext, no or several
  candidates → no link, nothing else changes; PandaScore alerts and known links are never affected.
- A link found later edits the existing card without a ping (reminder / started / result, within their correction
  windows); the footer then credits Liquipedia: "Kaynak: PandaScore · Link: Liquipedia".

**Without any Liquipedia link** nothing else changes: PandaScore match data, reminders, lifecycle cards and results never
depend on Liquipedia; the card simply has no "Maç Sayfası" field. The legacy `Esports:VerifiedMatchLinks` setting is
still parsed for backward compatibility but is **not** a supported workflow.

## Capabilities (as implemented)

| Capability | PandaScore adapter | Liquipedia adapter | Valve adapter |
|---|---|---|---|
| Fixtures (upcoming) | ✅ | ✅ | — |
| Results | ✅ (free-plan population NOT_VERIFIED) | ✅ | — |
| Tournaments | ✅ | ✅ | — |
| Team list (from match data) | ✅ (provider team ids) | ✅ | — |
| **Verified live status** | ✅ `running` (stated by PandaScore) | ❌ **unavailable** — LPDB has no live flag (VERIFIED: Liquipedia's own MatchTicker treats "not finished and start passed" as ongoing; that is not evidence of play) | — |
| Postponed / rescheduled / cancelled | ✅ (status + `rescheduled` flag) | partial (no flag) | — |
| Rankings | — | — | ✅ global VRS |

Consequences in the product: reminders are always "planned start" reminders. With PandaScore a provider-stated `running`
state (observed after a scheduled state) sends a "Maç başladı" card; with Liquipedia a passed start time is only shown as
"awaiting result" and no started card exists. Clock time alone never means "started".

## Liquipedia is legacy/optional

Select it with `Esports:Provider:Name=Liquipedia` (then `Esports:MatchPollMinutes` must be ≥ 10 for its 60 req/h budget).
Normal operation does not need a Liquipedia key.

## Liquipedia (LiquipediaDB API v3)

### Access and plans — current official status (2026-09-25)

- **Terms** (VERIFIED 2026-09-25, live page https://liquipedia.net/api-terms-of-use): LPDB access is granted "upon
  approved request"; **rate limit all requests to no more than 60 requests per 1 hour**; follow the dashboard
  documentation; do not share API keys. General section (both APIs): re-use / cache results for as long as possible,
  attribute Liquipedia (CC BY-SA 3.0), no automated access to HTML pages.
- **Plans** (as shown on the official Liquipedia API page, 2026-09-25): **Basic and Premium are currently "temporarily unavailable"**; on the
  commercial side **Enterprise** is offered. The older $49 / $199 prices (archive 2026-06-18) are **no longer current**.
- **Free access**: by **application** only, for open-source educational / non-commercial public / community projects,
  and in most cases **time-limited**. Liquipedia decides whether a project qualifies (NOT_VERIFIED for TSQ Bot).
- **TSQ Bot**: the source is public (https://github.com/Torokal/TSQ-Bot), so free access can be requested. Without an
  approved key the free MediaWiki API fallback provides the links (see above), and PandaScore runs
  without Liquipedia.

### Technical notes

- **Rate limit**: "no more than 60 requests per 1 hour" for all requests (VERIFIED, terms). A third-party 429 message
  suggests per-table enforcement (VERIFIED (3rd-party)), but TSQ Bot budgets conservatively with **one shared bucket
  for all LPDB requests** at `RequestsPerHour × BudgetShare` (default 60 × 0.8 = 48/h; every HTTP attempt including
  retries spends a token) and validates the polling config against it at startup: as match provider, matches every
  10 min × ≤5 pages (≤30 req/h) + tournaments every 6 h; as link source, ≤10 req/h (see above).
- **Headers**: `Authorization: Apikey <key>` (VERIFIED (3rd-party) OpenAPI copy) and gzip. **User-Agent**: the current
  terms require a custom User-Agent with contact information **explicitly in the MediaWiki API section** (VERIFIED
  2026-09-25); the **LiquipediaDB section does not state it separately**. TSQ Bot does not use the MediaWiki API, so a
  contact UA is **not** a requirement for LPDB here. TSQ Bot still always sends a custom UA: the operator's
  `Esports:Liquipedia:UserAgent` if set (recommended, e.g. `TSQBot/0.1 (<your URL>; <your e-mail>)`; Doctor shows a
  hint without contact), otherwise the product default `TSQBot (https://github.com/Torokal/TSQ-Bot)`. It rejects the
  upstream developer's identity.
- **Errors**: 403 invalid key, 404 no data, 429 over limit, body `{"error":[...]}` (VERIFIED (3rd-party)). TSQ Bot
  maps 401/403→AuthFailed, 429→QuotaExceeded(+Retry-After), 404→SchemaError (never "empty"), 5xx→bounded retry then
  TransportError, malformed JSON / missing `result`→SchemaError.
- **Pagination**: `limit`/`offset`; max limit NOT_VERIFIED (3rd-party clients cap at 1000). TSQ Bot uses 200 and at
  most 5 pages; a full last page yields `Partial`.
- **Dates**: `date` is UTC `YYYY-MM-DD HH:MM:SS` (INFERRED, strong: official Lua `Date/Ext` + real record timestamp).
- **Fields used**: match2id, date, dateexact, finished, winner ("0" = draw), status (`notplayed`), resulttype/walkover
  (deprecated, fallback only), bestof, section, tournament, pagename, parent, liquipediatier(type), publishertier,
  stream, match2opponents (type, name, teamtemplate.page/name/shortname, score, status S/W/L/D/FF/DQ),
  match2games (map, scores, winner, status). VERIFIED against Help:LiquipediaDB/Match (rev 2026-09-03).
- **License / attribution**: content CC BY-SA 3.0; attribute Liquipedia and link (VERIFIED). Every message has
  "Kaynak: Liquipedia (CC BY-SA 3.0)" and a link. Logos are not used.
- **Caching**: "re-use / cache your API results for as long as possible", no HTML scraping, don't share keys (VERIFIED
  2026-09-25). One shared fetch for all guilds; last good data (match provider data and the HLTV link candidates) is
  persisted and restored after restart with its original timestamp; a restart does not trigger an early request.

## Valve Regional Standings

- Repo https://github.com/ValveSoftware/counter-strike_regional_standings, HEAD `84ccfa4d751f…` (2026-09-09,
  "Updating Regional Standings for 9/7/2026") — VERIFIED.
- **No LICENSE file** (VERIFIED). Files credit HLTV.org event data. TSQ Bot displays standings with source, publication
  date and attribution; test fixtures are synthetic (no copied rows).
- Layout: `live/<YYYY>/standings_global_<YYYY>_<MM>_<DD>.md`; table `| Standing | Points | Team Name | Roster | |`,
  heading repeated; 2024 files used hyphenated dates (VERIFIED). Parser is header-based and date comes from the file name.
- Cadence: monthly (first Monday) since 2025-03 (INFERRED from tree); TSQ Bot polls every 12 h. GitHub unauthenticated
  API: 60 req/h — TSQ Bot uses 1–2 per refresh.
- **Team matching** (docs/NOTIFICATIONS.md#vrs): exact → configured alias (`Esports:TeamAliases`) → normalized
  (strip "team/esports/gaming/clan/club/gg") only if unique; otherwise Ambiguous/NotFound and **never** used by filters.

## Live contract tests (Phase F)

When a key is available: run a small, authorized sample (≤ 5 requests) against LPDB, store the raw response as a
contract fixture **only if** its license permits (CC BY-SA 3.0 → with attribution), and compare parser output. Until
then this is **NOT_RUN / BLOCKED**.
