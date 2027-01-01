# Staff audit log

`/audit-log`, for commissioners and sysadmins (also linked from the Commissioner Dashboard): what staff changed on the
site, newest first, a page at a time. Each row shows when, who (linking to their profile), the action, and a summary that
links to the page of what changed when there is one. The page reads `GET /api/staff-actions`.

## What is written

A `StaffAction` row (`Auth.StaffActions`: the actor's user ID, the UTC time, a short action name, a one-line summary and an
optional site link) is written for every change a **staff member** (a user in the Commissioner or Sysadmin role,
`SiteRoles.Staff`) commits that raises one of the domain events below. A change with no current user (a background job, the
queue's tick) or by anyone else (a player, a captain) writes nothing. The table keeps its row history like every other.

The writers are before-commit handlers (`GrifballWebApp.Infrastructure/Audit`, see
[architecture.md](architecture.md#domain-events-and-live-updates)): the row is added in the change's own transaction, so it
commits with the change or not at all. The current user is asked once a commit (`StaffActionLog`), and a commit writes one
entry for each action and subject: a season edited twice is one entry. A summary names what the event's aggregate already
carries (a season's or team's name; a match's teams when they are loaded) and otherwise the ID ("Match 123", "User 7"):
describing an event never reads the database, and a user's login name is never written.

| Events | Action | Link |
| --- | --- | --- |
| `UserMergeChanged` | Users merged / Merge undone | `/usermanagement/merges` |
| `GamertagClaimChanged` | Gamertag claim pending / approved / rejected | `/usermanagement/claims` |
| `SeasonMatchCreated`, `Canceled`, `Scheduled`, `TeamsChanged`, `Decided` (by games, forfeit or BYE), `Reopened`, `ResultChanged`, `RescheduleChanged` | Match created, canceled, scheduled, teams changed, decided, reopened, result changed; Reschedule changed | `/seasonmatch/{id}` |
| `SeasonCreated`, `Edited`, `Announced`, `Scheduled`, `AwardsChanged`, `AwardsPublished`, `AwardVotingChanged`, `ChampionsChanged`, `TimeslotsChanged`, `CaptainsLockChanged`, `CopiedFrom` | Season created, edited, announced, scheduled, awards changed, awards published, award voting set up, opened, closing time changed, closed or reopened, champions changed, timeslots changed; Captains lock changed; Season copied from | `/season/{id}` |
| `BidDraftRulesChanged`, `TeamMoneyChanged`, `PlayerValueChanged`, `BidPlaced` (by staff for a captain, not a captain's own), `BidRemoved`, `BiddingEndedChanged` | Bid draft changed; Team money changed; Player value changed; Bid placed for a captain; Bid taken away; Bidding ended or opened | `/season/{id}/draft` |
| `SeasonRulesChanged` (written, published, unpublished, copied from another season) | Season rules written / published / unpublished / copied | `/season/{id}/rules` |
| `TeamFormed`, `Renamed`, `CaptainChanged`, `RosterChanged`, `Disbanded`, `PlayerJoinedTeam`, `PlayerLeftTeam` (each with the time when staff gave an earlier one; not a trade's, which has its own entry), `PlayerDrafted`, `PlayerUndrafted`, `PickMoved` | Team formed, renamed, captain changed, roster changed, disbanded; Player joined a team, left a team; Player drafted, undrafted; Pick moved | `/season/{seasonID}/team/{teamID}` |
| `PlayerSignedUp`, `SignupChanged`, `SignupWithdrawn` (with the choice and the reason) (the reason is staff's and the player's alone to see: never the public page, live updates or the public tools), `SignupWithdrawalLifted`, only when staff made the change for the player (`ByStaff`: not a player's own signup, a season copy or a merge) | Signup added, changed, withdrawn; Signup allowed again | `/season/{id}/signups` |
| `TradeChanged`, staff's decision only (a captain's answer or withdrawal is a player's action) | Trade approved, rejected | `/season/{seasonID}/trades` |
| `StatFlagCleared`, `Dismissed`, `Reopened` | Stat flag cleared, dismissed, reopened | `/stat-flags` |
| `LowPriorityChanged`, `PlayerStruck`, `PlayerBanLifted`, `MmrAdjusted` | Low priority given, changed, lifted; Strike given; Ban lifted; Rating adjusted | `/profile/{id}` |
| `LateLeagueMatchDecided`, `LateLeagueMatchCanceled`, `LateLeagueMatchChanged`, `PlayerQueued`, `PlayerLeftQueue` (not a staff member's own queueing) | Late League match ended by staff, decided, canceled, changed; Added to the queue; Taken off the queue | `/late-league` |
| `UserChanged`, only when the actor is not that user and no event above names the same user in the commit | User changed | `/profile/{id}` |

A user merge moves the merged-away user's entries to the user kept (`UserMergeService`, like their reschedule requests),
since the actor's foreign key is restricted.

## Who is the current user

A request's user, a SignalR call's, a Discord interaction's or message's (`DiscordInteractionPipeline.SetCurrentUserAsync`, which
also sets the ambient user the chat's tool calls read). A job's run writes nothing, even one a staff member started from the
Jobs page (`JobScope`, marked by `JobUser.Apply`): what an import or a pull changes is the job's, not staff's by hand.
