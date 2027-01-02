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
| Discord | `/admin awards list\|give\|remove\|publish\|withdraw\|vote-add\|vote-remove\|open\|closing\|close\|reopen`; publishing posts the awards in the events channel (once, for a public season) |
| Agents | `get_season_awards`, `suggest_season_awards`, `give_season_award`, `change_season_award`, `remove_season_award`, `publish_season_awards`, `withdraw_season_awards` |
| Audit log | "Season awards changed" for every change, "Season awards published" when staff publish |
| Live | `staff:awards` (the editor), and the season's and the winners' topics |
| Dashboard | An ended season is asked for "Awards given", then "Awards published" while drafts remain |

## Suggestions

`SeasonAwardService.SuggestAsync` suggests the season's regular season leaders (goals, kills, assists, carrier kills, sprees, K/D)
from `SeasonStatsService`. An award's name is never made up: it is the most used name, among the archive's awards of the league's
other seasons, that names the stat (its words are in the metric's list, without "one game", "team", "record" or "career"). A stat
no past award names has no suggestion. Staff decide: a suggestion only starts the form.

## Voting

The season's players vote on its awards: the main way to decide them. Staff give by hand what a vote can't decide (a stat record) and for corrections.

- **Set up.** Staff put awards to the vote (`SeasonAwardBallot`: a name, and whether a player or a team can win it), then open voting with a closing time
  they may change while it is open (`Season.SetUpVoting`, `OpenVoting`, `ChangeVotingClose`). They may close a first vote early (`CloseVoting`); otherwise the
  `award-voting` job closes it at the closing time (`CloseVotingIfDue`).
- **Only after the season.** Voting opens, and any award (voted or given by hand) is published, only once the season is over: its final is decided
  (it has champions) or its end date has passed (`Season.IsOverAt`). Drafts may be prepared any time. If a final is undone while voting is
  open, voting runs on and its winners wait as drafts until the season is over again.
- **Reopening.** Staff may reopen closed voting with a new closing time (`Season.ReopenVoting`) at least a day away. A reopened vote ends only at
  its closing time: staff can't close it by hand, nor move its closing time to less than a day away, so nobody can time a count to one voter. A first vote
  may still be closed early.
- **Staff's choice stands.** In a reopened vote, an award staff gave or changed by hand (its name, winners or values) is left off the ballot
  (`Season.AwardsLeftOffBallot`): the site's ballot, `/vote` and the tools don't offer it, a vote sent for it anyway is refused with why, and staff see which are
  left off in the editor, `/admin awards list|reopen` and the tools. Removing the award puts it back. Renaming an award on the ballot renames its
  entry too (never onto another entry's name), so it stays left off; with a new result waiting, the announced award takes the name as well. Votes are kept, players add or change them, staff may
  add a missed award, and closing counts again. The earlier count's unpublished winners go; an award staff gave or changed by hand stays. Winners
  already published stay shown until staff publish the new result, which replaces them; staff are warned and confirm first. A new result with the
  same winners changes nothing.
- **Who votes.** A player on a team's roster of the season, captains included; free agents, substitutes and those who only signed up don't. One vote an
  award (`SeasonAwardVote`, unique per ballot and voter), changeable until voting closes. The season checks it (`Season.CastVote`, against the roll the service
  reads: `VotingRoll`), and the unique index backs it. Candidates are the season's rostered players, or its teams.
- **The count.** When voting closes, whoever has the most votes wins each award; those tied all win. The winners are drafts, published as any award staff gave.
- **What nobody sees.** No count while voting is open, to staff either, and never who voted for whom: no API, Discord reply, tool or audit entry
  carries a vote or a count, and casting a vote raises no domain event. A player sees only their own choices.
- **Where.** Staff: the voting section of the awards editor, `/api/seasons/{id}/awards/voting`, the agents' `set_up_award_voting`, `remove_award_from_voting`,
  `open_award_voting`, `change_award_voting_close`, `close_award_voting`, `reopen_award_voting` and `get_season_award_voting`. Players: `/season/{id}/vote` (linked from the
  season page while voting is open), `/vote show|cast`, and the tools `get_award_voting`. Opening voting posts in the events channel
  with a button that opens the ballot.
- **Audit log.** "Award voting set up / opened / closing time changed / closed / reopened" by staff.
- **Dashboard.** A season that is over is asked for "Awards set up for voting, or given"; open voting shows when it closes; drafts waiting show "Awards published".

Decided by the owner: voting for yourself or a teammate is allowed; a tie gives the award to every tied candidate; there is no minimum number of
votes; a player taken off a roster neither votes nor can win; votes are kept and stay secret.

A user merge moves a voter's vote (the kept user's stays when both voted) and the votes for the merged user. **Undoing a merge leaves the votes with
the account that was kept**: the merge's record holds none, so that it never says who voted for whom.
