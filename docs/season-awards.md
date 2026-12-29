# Season awards

A season's awards (its MVP, a Best Duo, a record) come from two places: the historical archive's import, and staff, who give
them to seasons played on the site (#885). Both are `SeasonAward` rows, parts of their `Season` (a row per winner).

## What staff give

An award staff give has a name, one or more winners in the order staff set, and an optional value for each winner. A winner is
a player, a team of the season, or a player of a team. The rules are the season's (`Season.GiveAward`, `ChangeAward`,
`RemoveAward`, `ArrangeAwards`, `PublishAwards`, `WithdrawAwards`): they refuse an award with no name or winner, a winner who is
neither a player nor a team or is listed twice, a team of another season, and a name the season has already (the archive's too).

- **Drafts.** An award is prepared as a draft (`IsDraft`): only commissioners and sysadmins see it, in the awards editor, on the
  season's page (a section marked not published), through `GET /api/seasons/{id}/awards/staff` and the agents' tools. The season's
  summary, its live updates and the winners' profiles carry published awards only. Publishing is by award (or all drafts);
  taking one back makes it a draft again.
- **The import never touches them.** `RecordArchivedAwards` changes and removes only the archive's rows (`GivenByStaff` false)
  and leaves out an archive winner of an award staff gave. A season with awards staff gave is not retired by the import, and
  its guardrail counts only the archive's awards. Staff cannot change the archive's rows either: they are listed apart.
- **A user merge moves them** with the archive's (`Season.MergeAwards`), drafts too.

## Where

| Where | What |
| --- | --- |
| Site | `/seasonAwardsEdit/:seasonID` in the Commissioner area, linked from the season editor and the dashboard; published awards on the season page and the winners' profiles; staff see drafts on the season page |
| Discord | `/admin awards list\|give\|remove\|publish\|withdraw`; publishing posts the awards in the events channel (once, for a public season) |
| Agents | `get_season_awards`, `suggest_season_awards`, `give_season_award`, `change_season_award`, `remove_season_award`, `publish_season_awards`, `withdraw_season_awards` |
| Audit log | "Season awards changed" for every change, "Season awards published" when staff publish |
| Live | `staff:awards` (the editor), and the season's and the winners' topics |
| Dashboard | An ended season is asked for "Awards given", then "Awards published" while drafts remain |

## Suggestions

`SeasonAwardService.SuggestAsync` suggests the season's regular season leaders (goals, kills, assists, carrier kills, sprees, K/D)
from `SeasonStatsService`. An award's name is never made up: it is the most used name, among the archive's awards of the league's
other seasons, that names the stat (its words are in the metric's list, without "one game", "team", "record" or "career"). A stat
no past award names has no suggestion. Staff decide: a suggestion only starts the form.

## Not built

Whether captains or players vote on some awards is undecided (#885); nothing here votes.
