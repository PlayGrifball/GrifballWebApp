# Historical import

The historical Grifball archive (AGLA, Late League, GWL, IGL and side leagues, 2008 onwards) is **not in the repository**.
The app downloads and imports it itself; the Node `archive-tools` scripts that used to compile it are gone.

## How it works

- **Sources** (`Event.HistoricalSources`): every workbook, page and channel of the archive, from the catalog in
  `GrifballWebApp.Historical/Sources/HistoricalSourceCatalog.cs` (written to the table at runtime: a fresh
  environment needs no setup). Each entry says what the import reads from it (season stats tabs, database tables of stats
  with a season column (`StatsTable`: the grifball.info backup, split by season, division and phase, its season IDs named
  in its entry since the workbook has no names), Waypoint game lists, per-game carnage tabs, the champions record, the
  Late League players list, the team standings). Dead sources are listed, never downloaded. A live source without a
  config says why in its entry (`Unread`): what it holds, and where that comes from already or what keeps it from being
  read (no layout for it, or a season it would need that is the owner's call).
- **Snapshots** (`Event.HistoricalSourceSnapshots`): a refresh downloads each enabled source (Google Sheets as their
  xlsx export, a tab's CSV when the export is refused; pages at their URL; Wayback captures at their permanent URL)
  and keeps the content only when its SHA-256 changed. The import reads each source's latest snapshot, so a sheet that
  went private or was deleted still imports from its last one. Snapshots are in the database, so they ride its backups.
- **Parsing** (`GrifballWebApp.Historical/Parsing`): the xlsx is read with ExcelDataReader into text cells and parsed into the same
  `HistoricalArchiveInput` the compiled JSON used to be; `HistoricalImportService` stays the only importer.
- **Stat columns** (`SeasonStatsParser.Columns`): a stats tab's columns are found by their headers. The Infinite stats
  tool's tabs (2025 on) count rounds, not games (an Infinite Grifball game is several rounds): their Rounds Won, Lost
  and Tied (and FL24's Goal Assists) are kept in the line's extended metrics, and the games played, wins and losses come
  from the season's per-game tab (a tab's `GamesSheet`: the Waypoint match export, a row per player per game, its
  Outcome 2 a win and 3 a loss). A per-game average (SL24's AVG Score, AVG Damage Dealt, AVG Damage Taken) is kept as
  its total, the average times the games.
- **Standings** (`StandingsParser`, a source's `Standings` tabs): a season's team standings in any of its sheets' layouts (a team per
  row under headers, a team per column beside labels, or a list of "Team (captain) (W-L)" cells), its columns found by their
  headers: each team's record, its rank (seed: Rank, Seed, Standing, or the table's order) and its final place (Place
  Finished, Playoffs, Playoff Ending). A standings name a few letters off the stats' team takes the stats' name. A team
  keeps them as `Team.ArchivedRank` and `ArchivedFinish`; the season page orders its standings by the sheet's ranks (one
  table's) and shows each team's finish.
- **Website games** (`GamesTableParser`, a source's `GameTables`): the grifball.com and grifball.info databases' game tables
  (grifball.com's Matches, grifball.info's Reach gb_teamstats, Winter League 2013's h_games and the 2011 Reach Summer League's
  agla_gamesreported), read with the stats table whose seasons they are of. Each game is a recorded game of its season
  with its players' lines where the database has them (grifball.com's grabs included: a season's grabs and grifball.com's
  batting, scoring and combined averages are then counted from them), and each forfeit a forfeited season match without
  games. grifball.com's games have no dates, so each is a series of its own.
- **Ladders** (`LadderParser`, a source's `Ladders` tabs and its `FinishesSheet`): a Late League season's ranked ladder, a row
  per player under headers (Division, League, Rank, LP, Streak, MMR, P/ Win, P/ Loss), in the tab's order. The past finishes
  tab ("Past Seasons": League, Rank and Pos under each season's heading) gives a player's place on its ladder. A ladder goes
  on its season (by name), or on a season of its own when no stats tab has one (the early seasons). Each row is a
  `MatchmakingLadderRank`; the Late League season page shows them under Ladder.
- **Result lists** (`GameResultsParser`, a source's `Results` tabs): a season's results where no per-game stats tab has its
  games: a table of Winner, score, Loser (and Host, VOD, Halo game, Map) rows under week and playoffs markers; cells such as
  "A over B 2-0 (5-1, 5-4)" or "A 2-1 B" with the game scores beside; or a Halo Infinite game history's rows without a match
  link (its forfeits, and games played without one). A calendar
  (`Calendar`) gives a game per scored entry of its cells ("9:30pm: A (5) vs. B (1)"). Each game is a recorded game without players (`RecordedGame.Vod`,
  `Host`, `IsForfeit`), its sides named as the season names its teams (the same letters or a few off, an abbreviation
  either way, a player or captain of the team, or the tab's `Teams` aliases), in the series its list puts it in; a series
  of forfeits is forfeited. A list of a season no stats tab has (`CustomSeason`) makes that season, its teams the list's.
  The AGLA 2019 game results' titles give a forfeit without a block its game, and a partial copy its other side.
- **Brackets** (`BracketParser`, a source's `Brackets`): a season's playoff bracket as its sheets draw it, either cell by
  cell (each series' two team cells, their seeds, its score and the cell its winner went on to: the layouts are in
  `HistoricalBracketLayouts`) or from a tab per round of game rows (Respawn). The import makes each series a slot of the
  app's bracket (winners', losers', grand final), each side from the slot its team last played or by its seed (the
  sheet's, else its standings rank), its result the sheet's; the season's playoff games go in the slot of their teams.
  A season without a bracket sheet still has its bracket rebuilt from the order its playoff games were played in.
- **Drafts** (`DraftParser`, a source's `Drafts` tabs): a season's draft board (a team per column: Team Name, Captain, and a
  row per round, a row of numbers above a round numbering its picks) or a TeamInfo table ("Draft Order", "Seed #: Draft
  Spot 3", or "Draft Pick" codes: C3 for the 3rd captain, R2P3 for a 2nd-round pick). A board's team is one the season
  has (by name, or its captain's team); its captain and picks are the season's players, a few letters off at most (a
  nickname is left out). The team's captain, its place in the draft order and each pick's round (and number, when the
  board gives one or its `Order` is `Linear`) are kept on its roster (`TeamPlayer.DraftCaptainOrder`, `DraftRound`,
  `DraftPick`), as the app's own draft keeps them. A board whose columns are no draft order (`Order` `None`: a bid draft's teams)
  gives captains and rounds but no order; bid prices wait for the bid draft (#19).
- **Jobs**: everything runs in the worker role through the historical import job queue (one job at a time):
  refresh, preview (a dry run: each season's transaction rolled back) and import. A preview shows what applying it
  retires too, a merged season's leftovers and a renamed season (with its recorded games, in a warning), imports the
  seasons without those leftovers, and counts the retirements in its totals. A preview (also one queued again after a
  restart) writes the catalog's source configs to the table first, as a refresh does, and reads each source's latest
  snapshot. A job pinned to snapshots (an applied preview, an approved season, a scheduled refresh's import) doesn't
  sync the configs itself: it reads with the stored ones, which a preview or the sources page may have synced
  meanwhile.
- **Schedule** (`HistoricalRefreshJob`, a Quartz job, daily by default): a scheduled refresh queues a guarded import of
  the seasons the changed sources make up, and nothing when nothing changed. A run that falls due while a job is queued
  or running tries again 5 minutes later. It can be paused on the page (or on the Jobs page, which also changes its
  interval); the schedule and the pause are its trigger in Quartz's tables, so they outlive restarts.
- **Guardrail** (`HistoricalImport:Guardrail`): a guarded import stops a season that would remove more than 20% of its
  stat rows or teams, or any championship, and lists it for review; a sysadmin applies or skips it.
- **VODs** (`Event.Vods`, `Event.VodTeams`; `Historical/Vods`): each refresh job also finds the YouTube channel
  sources' videos, one row per video ID: the channel page's latest snapshot, the archive's capture (`VodArchive`), the
  uploads feed (`/feeds/videos.xml`, the latest ~15, no key) and, when `YouTube:ApiKey` is set, the Data API v3 (every
  upload, durations, exact dates). Shorts and clips under 3 minutes are left out. Titles ("SL24 Week 3 - A vs B",
  "Late League S7 Grand Final") are matched to a season (named, or running when published), its teams and their
  match; a confident match shows on the match, season, team and player pages, an unsure one waits on the VOD Review page
  (`/vod-review`, commissioners and sysadmins). Their link or dismissal is never changed by a later refresh. Each import matches the
  undecided ones again. The player is youtube-nocookie.com, loaded only on Play.

## Provenance

Every row the import makes, reads or changes says where it came from (`Event.HistoricalProvenance`), so bad data can be
tracked back to its sheet: the entity (its type and key: `User` 4182, `Team`, `Season`, `SeasonMatch`, `RecordedGame`,
`PlayerSeasonStat`, ...), the source (catalog ID), tab, cells (an A1 range, the sheet's own row numbers with its empty rows
counted) and their text, the snapshot and job it was read from, and why when the import decided something ("Placeholder for
Rayzyr: no account, earlier row, gamertag history or placeholder of the season has the gamertag").

- **Origins** (`ArchiveOrigin`): each parser puts the cells it read a record from on the record (a stats row, a standings row,
  a draft board's column and each pick's cell, an award's cell, a bracket slot's two team cells, a schedule cell, a result
  row, a carnage report's block and each player's row, a website database's row, a Waypoint link's cell, a players list's
  row, a ladder row). A game a schedule dated also keeps the schedule's cell (`DatedBy`). An uploaded archive's records have
  none; its seasons fall back to their workbook and tab.
- **Rows** (`HistoricalProvenanceLog`): the import notes each entity with its record's origin as it goes and writes the rows
  in the season's transaction once its rows are saved, so a dry run or a stopped season leaves none. `Created` rows (the
  cells that first made the entity) stay; `Read` rows are the latest run's, replaced each time a run reads the entity again from the same source (a partial run leaves
  what the other seasons' sources said);
  `Changed` rows (a players list linking a Discord ID, setting a region, merging a placeholder) stay. Keyed by name, not by
  foreign key: a row of any table, and a deleted one still says where it came from.
- **Everyone's view**: the season, teams, draft board, player grades, team, season match, match, player and Late League
  season pages have a View sources link (`app-source-button`, shown when something is recorded) reading
  `GET /api/sources/{page}/{key}`: the page's entity and what it lists. Unannounced seasons stay staff's, and a `Changed`
  row is given without its why (a merge's names login names).
- **Reading it**: `GET /api/historical-provenance?entity=User&key=4182` (a user's include the placeholders merged into them)
  and `GET /api/historical-sources/{sourceID}/provenance?sheet=...` (what a tab made), sysadmins only; the Historical Import
  page has a lookup. Rows link straight to their cells: a source that is one Google Sheets tab by its gid, a whole workbook by
  its tabs' gids, which each refresh lists with the Sheets API (the xlsx export doesn't give them; `HistoricalSource.TabGids`).
  It reads them as the export to Google Sheets' service account (`GoogleSheets:Key`, the chart's `backend.googleCredentials`),
  which can open any sheet shared by link. An Excel file kept in Drive (an uploaded .xlsx Google opens in its Office mode) is
  refused by the Sheets API, so its gids come from its editor's page instead (`HistoricalSourceFetcher.PageTabGids`, as a
  visitor opens it), which embeds every tab, hidden ones too. That page is no API: should Google change it, those workbooks'
  rows link the workbook and name the tab and cells, as do sheets neither gives.
- A stats row whose team a roster tab gave (`RosterSheets`, roster tabs of another source) points at the roster's cell for
  its team (`ArchivePlayer.TeamOrigin`); a bracket drawn from per-round tabs names each series' rows. Rows imported before
  provenance began have no Created rows: the import didn't record them then.

## Using it

Sysadmins: SysAdmin > Historical Import (`/sysadmin/historicalimport`). "Refresh sources" downloads;
"Import" runs a preview first, listing what each season would lose, then "Apply this import" imports exactly what was
previewed. A compiled archive (the old JSON files) can still be uploaded with `POST /api/historical-imports`.

## Reading it

An imported season is a season like any other, read through the same endpoints and pages as one run in the app or by
the Discord bot; there is no separate archive API. What makes it imported is `Season.HistoricalSourceID` being set.

- **Seasons**: `GET /api/seasons` (the seasons page and the home page's past seasons) and
  `GET /api/seasons/{seasonID}/summary` (the season page). Every DTO of or about a season carries `SeasonInfoDto`, projected in
  one place (`Seasons/SeasonInfoDto.cs`).
- **Stats**: `SeasonStatsService` is the only reader of season player stats, for the season page, team page, profiles and
  leaderboards. A player's phase of a season (regular season or playoffs) is totaled from its games where the app has
  them (`PlayerGameStatsQuery`: Waypoint matches and recorded MCC games), otherwise from the sheet's stored totals
  (`PlayerSeasonStat`), never both. Career totals are `CareerTotals`, over seasons and Late League alike.
- **Late League** is matchmaking (random, skill-matched sides, like the queue), not a season: the import makes each
  archive Late League season (league or format Late League, or a name starting "Late League") a `MatchmakingSeason`,
  its games finished `MatchedMatch`es of recorded games, its sheet totals `MatchmakingPlayerStat` rows and its ladder
  `MatchmakingLadderRank` rows. No teams,
  series, playoffs or titles. `MatchmakingStatsService` reads its stats (games first, as for seasons), for
  `GET /api/late-league/queue` (the Discord queue's games: Late League as it is played now), `GET /api/late-league/seasons`,
  `GET /api/late-league/seasons/{matchmakingSeasonID}`, profiles and the career leaderboards.
- **Records and titles**: a team's record is `TeamRecord.Of` (its matches, or its sheet's record when its matches are
  not in the app); titles are written by `ChampionshipService`, from the bracket for the app's seasons and from the
  champions record for imported ones (their bracket, the sheet's or one rebuilt from game order, decides nothing).
- **Editing**: an imported season can't be edited in the season editor: the next import would revert the edit. Correct
  it in its spreadsheet.

## Testing against the real archive

`GrifballWebApp.HistoricalArchive.Test` runs the import on the whole archive, not on workbooks built in a test: each
source's sheet is parsed with the catalog's current config and imported into a fresh SQLite database, and its tests
say what every season should have (teams, stats, captains, a champion, a bracket when it had playoffs), each naming the
seasons that fall short. CI builds it but never runs it. Run it while working on the import:

```sh
# Fill the copy (.historical-archive/ in the repository, ignored by git) from the test environment's snapshots and
# Google, then run. The fill only reads the database (ApplicationIntent=ReadOnly is a hint, not a guard). Keep the
# database's password in the environment (DB_PASSWORD), never on a command line that is logged.
kubectl -n grif-test port-forward svc/sqlserver 14330:1433 &
GRIF_HISTORICAL_FILL=both \
GRIF_HISTORICAL_DATABASE="Server=127.0.0.1,14330;Database=GrifballWebApp;User Id=grif_app;Password=$DB_PASSWORD;Encrypt=True;TrustServerCertificate=True;ApplicationIntent=ReadOnly" \
  dotnet test GrifballWebApp.HistoricalArchive.Test

# Afterwards, from the copy as it is (a config or parser change needs no fetching):
dotnet test GrifballWebApp.HistoricalArchive.Test
```

- `GRIF_HISTORICAL_FILL`: `database` (each source's latest snapshot in `GRIF_HISTORICAL_DATABASE`; it has the sheets
  that have gone private), `download` (as a refresh downloads them), or `both` (the database's, then a download over each
  still public). Unset: the copy as it is. With no copy, every test is ignored.
- `GRIF_HISTORICAL_DATABASE_PROVIDER`: the database's kind, `SqlServer` by default.
- `GRIF_HISTORICAL_ARCHIVE`: the copy's folder, instead of `.historical-archive/`.

A run leaves `import.db` (the imported database, to query) and `summary.md` (each season's teams, captains, stats,
matches, playoff matches and titles, and the build's and import's warnings) in the copy's folder. A fill and run take
about 4 minutes; a run from the copy, under 2.

### Build warnings the sheets account for

The build (reading the sheets into the import's input) warns of what it leaves out. These are left out because the sheet
has no more, so `Build_HasNoWarnings` expects exactly them, worded as the build words them
(`ArchiveSourceTests.Accepted`): any other warning, one of these with another count, or one of these gone fails it
(of a copy lacking a source, the warnings of that source and of those that read from it aren't compared). When a sheet is corrected or a warning's cause is read,
change both.

| Source and tab | Left out | Why |
|---|---|---|
| WL21 Legacy Stats, `Game Results` | 16 results | The winner or loser cell is blank. All 16 match series on the `NH` (No Handlebars) tab, but the results don't name it. |
| H3 Action League 22 Stats, `Match_History` | 1 game | A game stopped after 77 seconds: only one side's rows have anything (the whole game follows it). |
| Late League main sheet, `H3S7_MatchH` | 1 game | The tab ends after three rows of one side. |
| SL19 Schedule & Stats, `Game Results` | 11 blocks | Titled "A vs B No Stats" (one "5-0 NO STATS"), with no player who won: no winner. |
| grifball.com, `Matches` | 2 games, 18 lines | Two games entered twice under one Bungie game ID (one copy names another opponent); the 18 lines are the second entries'. |
| grifball.com, `Match_Players` | 23 lines | 17 rows copied, and 6 of guests who share one gamertag ("jediphoenix7(G)", "XXJones21(G)"). |
| grifball.info, `hr_pstats` season -1 | 4737 rows | All-time totals, not a season: `h3_pstats`'s rows again. |
| grifball.info, season 14 (`hr_pstats`, `gb_teamstats`) | 363 rows, 193 games | Deliberately not read: Summer League 2011, read from the `agla_*` tables, which hold the same 193 games. |
| grifball.info, `agla_playerstats` season "rush" | 1 row | Every other value in it is NULL. |
| grifball.info, `gb_teamstats` | 128 rows | Forfeits of Spring and Summer League 2012: their game ID is 0 or -1, so no game pairs the two sides. |
| grifball.info, `h_games` | 2 rows | One match reported twice, each naming a winner that is neither of its teams. Its game is read from the player lines. |
| grifball.info, `h_games` lines | 18 lines | Two games' rows entered twice, and two player IDs with two different lines in a game. |
| grifball.info, `agla_gamesreported` | 13 forfeits, 5 lines | The forfeits name no season (and have no date); the lines are second guests under one gamertag ("panigh (g)"). |
| SML17 Standings & Schedule, `Schedule` | 1 result, 14 meetings | "TANK over JFLB" has no score; the other 13 are written "A v B", with no result. |
| SL19, `Schedule` | 5 meetings | Their games are the "vs ... No Stats" blocks. |
| FL20 PC, `Full Schedule` | 2 meetings | "FB vs USA ... FF" has no result in `Game Results`; "(Game 2)" of a series whose games the first meeting dated. |
| WL20 Reach PC, `Full Schedule` | 7 meetings | Against "Free Agents", which the import takes for no team (its standings tab lists them with a captain and wins). |
| WL21 Schedule, `Legacy Schedule` | 10 meetings | 9 are "MM"'s (the team of the blank results), 1 is "G over Z", which names no known team. |
| SL23 Reach Stats, `Schedule` | 4 meetings | Make up week rematches `HR_MatchH` has no second game of. |
| SL23 Reach Stats, `Schedule` | 9 rows | A list of every pair's rescheduled dates, below the weeks: no week's matches. |

### In CI: `historical-archive.yml` and `historical-archive-public.yml`

The same tests run in CI: `historical-archive-public.yml` on every PR that changes the import (`GrifballWebApp.Historical`,
the real-archive tests, `Application/Historical`, `Domain/Archive`, the workbook reader), and either by hand (Actions >
Run workflow, on any branch).
Both fill a copy once, run this commit's import and its base's on it, and report each season whose counts changed: in
the run's summary, and on a PR from this repository a comment each, kept up to date. The import's known gaps don't fail
them; a check that passed on the base and fails on the change (a regression) does, and the report names it.
The report also gives the Historical layer's line coverage in this commit's run: `historical-archive-public.yml` fails below
90% (`min-coverage`), the in-cluster run only reports it. It counts the code whose result depends only on the sheets and
runs as the suite builds and imports them (the parsers and builder, the import, the sources' catalog and configs); it
leaves out, by file, the network (the fetcher, a refresh), the hosted app (the worker, the scheduled refresh, the
registration) and the job queue's bookkeeping, which their own tests cover (`GrifballWebApp.HistoricalArchive.Test/coverage.runsettings`).
The summaries and imported databases are each run's artifact. They share `historical-archive-run.yml`; they differ in
where they run, so in what their copy can have:

- **`historical-archive.yml`**: the org's in-cluster runners (`grif-k8s`). By hand only: every source the import reads is
  public, so the PRs' runs are GitHub's, and the cluster's memory stays the cluster's (its PR trigger is in the
  workflow, commented out, for a sheet the import reads going private). The test environment's snapshots, through
  the chart's read-only `database.logins.archiveReader`, then a download: every source, a sheet that went private
  included. The test environment scales to zero when idle: the run first wakes it through Sablier
  (`.github/scripts/sablier-wake.sh`), up to 3 minutes for it to be ready and 3 more for its SQL Server's port, and keeps
  it up 30 minutes. Never a fork's PR: a self-hosted runner doesn't run outside code.
- **`historical-archive-public.yml`**: GitHub's runners, downloaded only, a fork's PR included. A sheet that went
  private or was deleted, which only the database still has, isn't in its copy: `Copy_HasEverySourceTheImportReads`
  warns of it instead of failing, the report lists it, and its seasons aren't imported on either side.
