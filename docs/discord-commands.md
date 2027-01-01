# Discord commands

The bot's slash commands cover most of the site. They call the same Application services as the site's controllers, so the
rules are the same in both places. `/help` lists the commands as registered, and `/help command:<name>` lists that
command's subcommands. The handlers are in `GrifballWebApp.Server/Commands`.

## Who may run what

- **Anyone.** Every command for a page the site shows signed out (`[AllowAnonymous]`) works without an account or a
  gamertag.
- **Personal commands** run as the site account linked to the caller's Discord account. A caller with no account, or no
  gamertag, gets the Verify Gamertag button (the bot's link to proving it on the site): the same flow as the queue's (`DiscordCaller`).
- **Staff commands** need the role the site's endpoint names, held by that linked account: commissioners and
  sysadmins, or sysadmins alone, as on the site. The bot makes no permission checks of its own. A Discord role grants nothing; only the site's
  Identity roles count.
- Replies about the caller, and every `/admin` reply, are ephemeral: only the caller sees them, so staff commands work in
  any channel.
- A refusal the site answers with a 4xx (`GlobalExceptionHandler.Expected`) gets the same message on Discord.

Seasons, teams, players and season matches autocomplete. A name typed without picking a choice is looked up too: the
exact name, else the only one whose name has it, else (for digits that name nothing) that ID. A typed name that fits
several is refused, and the caller is asked to pick one, so a staff action never lands on a guess.

With no season named, a command means the one that fits what it's for (`SeasonService.GetDefaultSeasonID`, which the
agents' tools use too):

| Purpose | Commands | Season |
|---|---|---|
| Current | `/season info\|standings\|schedule\|stats\|grades\|bracket\|rules`, `/admin bracket seed` | The running one, else the one that ended last, else the next to start |
| Upcoming | `/season signups\|draft`, `/draft`, `/signup`, `/availability show`, `/admin draft`, `/admin rules` | The next to start, else the running one, else the one that ended last |
| Active | `/admin schedule show\|run`, `/admin dashboard` | The running one, else the next to start, else the one that ended last |

**A season not announced yet** (it hasn't started and its `PublicAt` hasn't passed) is a commissioner's and sysadmin's
alone, as on the site (#435):
- Replies the channel sees use the public view, whoever asks: a hidden season, its teams and its matches are no such
  thing, by default, by name or by ID, and aren't in the autocomplete.
- `/admin` replies are only the caller's, so its options list and find the seasons and matches the caller may see
  (`StaffSeasonAutocomplete`, `StaffSeasonMatchAutocomplete`).
A gamertag option (`/matches`, `/player pull`) is an Xbox account, sent as its XUID when picked. Its list has the accounts
by current gamertag, then (from two characters typed) by a past one, shown as `Old Name (Previous Gamertag) · now New Name`, as the site's quick
search lists a player by a past gamertag. A gamertag typed without picking finds an account by its current gamertag
only: an old name finds nothing unless it is picked from the list (`CommandLookups.XboxAccount`).
Discord has no date option, so times are typed in UTC, like `2026-11-20 20:00`.

Discord allows one command 8000 characters (names, descriptions and choice values of everything under it), and refuses the
whole registration, so startup fails, when one is over. `/admin` is by far the largest: keep its descriptions short.
`DiscordCommandLimitsTests` holds every command to Discord's limits.

Every command answers Discord at once (deferred), then looks things up: Discord gives an interaction 3 seconds. A transport
test sends every registered command and fails one whose first answer isn't a deferral (`DiscordTransportTests`).

## Anyone

| Command | What it shows |
|---|---|
| `/season list\|info\|standings\|schedule\|stats\|grades\|signups\|bracket\|rules\|draft` | A season's pages; with no season named, the one its purpose means (see above) |
| `/draft board` | A bid draft's captains with their money, and its open bids ([Bid drafts](bid-drafts.md)); with no season named, the next to start |
| `/team info\|roster\|history\|matches\|vods` | A team's page |
| `/player profile\|stats\|commendations\|history\|vods` | A player's profile; with no player named, the caller's own (needs their gamertag) |
| `/matches` | An Xbox account's recent Halo matches as the site saved them (the agents' `get_recent_games`); with no gamertag, the caller's own. It pulls nothing from Halo: `/player pull` does |
| `/match info` | A season match: when, result, games |
| `/match game` | A Halo game by its match ID |
| `/leaderboard top\|rank` | The all-time boards |
| `/lateleague seasons\|season\|event` | Late League seasons and their top players; a Late League event's top 10 (with none named, the current event, else the latest; its autocomplete offers the events that have started) |
| `/events` | Upcoming signups, drafts and seasons |
| `/trade list` | A season's approved trades |
| `/search` | Players, teams and seasons |
| `/queue status` | The Late League queue's size, and the caller's place in it |
| `/availability show` | A season's match times, in league time (US Eastern) |
| `/help` | The commands |

## Personal (an account with a gamertag)

| Command | Same as on the site |
|---|---|
| `/verify` | Prove your gamertag is yours (a link to the site, which offers Sign in with Xbox and the Xbox account connected to your Discord; typing a gamertag is for sysadmins) |
| `/queue join\|leave` | The queue page's Join and Leave (also the queue message's buttons) |
| `/me region` | Profile: region. With no region given, a modal to pick it from (a radio group of the regions and None) |
| `/me claim\|claims` | Profile: claim a past gamertag, your claims |
| `/me logins` | A link to the profile page: linking a sign-in runs in a browser |
| `/signup` | The signup form. With nothing to change given, it opens the signup modal: team name, captain, draft help and the times you can play (up to 30; more on the form). With options given, those change and the rest keeps its value (times included). Player or Sysadmin |
| `/draft bid` | A bid on a player of a bid draft, for the caller's own team; staff may name the `captain` it is for. The draft channel's player menus and each bid's Bid button ask how much in a form, for the caller's own team |
| `/reschedule request` | The reschedule request form. The service decides who may (a player on either team, or a commissioner). `match` lists your own open matches (both teams set, no result): a commissioner's own first, then every other. `new_time` offers the match's best times (`/reschedule suggest`'s). With no `reason`, a modal asks for it and the time, the time starting as the one typed, else the best one |
| `/reschedule suggest` | The best times for a match from its season's timeslots, each with how many of each team's players can play and its warnings. The agents' `suggest_match_times` |
| `/trade offer\|mine\|answer\|withdraw` | A captain's trades, as their team page has them. `offer`: one of your `player`s `for` another team's (both lists are of who can be traded, in the seasons whose draft is over or that have started, and whose playoffs haven't started). `mine`: your teams' open trades, those to answer first, with Accept and Decline, or Withdraw, under the first five. `answer` and `withdraw` take any of them by its number. The agents' `offer_trade`, `answer_trade` and `withdraw_trade` |
| `/match pull` | A season match page's Pull buttons: queues the pull of its players' recent games from Halo (back to the season's start, when asked; left out, a modal asks with a checkbox). The agents' `pull_season_match_games`. Player, Commissioner or Sysadmin |
| `/player pull` | An Xbox account page's Pull button: queues the pull of the account's recent games (yours when no gamertag is given). The agents' `pull_xbox_account_games`. Player, Commissioner or Sysadmin |

## Staff

| Command | Role |
|---|---|
| `/admin dashboard\|overdue`, `/reschedule pending\|decide` | Commissioner or Sysadmin. `dashboard` is the site's Commissioner Dashboard for a `season`: its stage and counts, what waits for staff, and what the season still needs, each linked to its page |
| `/trade pending\|decide` | Commissioner or Sysadmin. The trades both captains agreed to, as the site's Trades page has them. Someone else on staff decides one you are part of (traded, or a captain) |
| `/admin match report\|forfeit\|undo\|time` | Commissioner or Sysadmin |
| `/admin rules publish\|unpublish` | Commissioner or Sysadmin. Shows a season's rules to everyone, or takes them back to a draft. The text is written on the site ([season rules](season-rules.md)); `/season rules` shows the published text, a long one cut with a link |
| `/admin season generate`, `/admin bracket create\|seed`, `/admin draft lock\|unlock` | Commissioner or Sysadmin. Generate and create name their season and are refused once a match is played (on the site too): they replace the matches |
| `/admin draft settings\|money\|value\|fill-values\|remove-bid\|end-bidding\|reopen-bidding` | Commissioner or Sysadmin. `settings` sets how the season is drafted and a bid draft's rules (what is left out stays), `money` a team's money (none given: the season's amount), `value` what a player is worth (the lowest bid on them), `fill-values` shows, and with `save` sets, half of what the league's last bid draft paid for the players with no value (the price beside it), `remove-bid` takes the highest bid on a player away, and the last two end the bidding or open it again |
| `/admin schedule show\|run\|apply` | Commissioner or Sysadmin |
| `/admin awards list\|give\|remove\|publish\|withdraw\|vote-add\|vote-remove\|open\|closing\|close\|reopen` | Commissioner or Sysadmin. The season's awards (see [season-awards.md](season-awards.md)): `list` shows them, drafts too, with what the leaders could be given; `give` makes a draft of an award with `winners` (players' gamertags or teams' names, separated by commas) and an optional `value`; `publish` and `withdraw` take an award by name, or all of them. `reopen` opens closed voting again for a number of `hours`, 24 or more, and that vote ends only then: `close` is refused, `closing` must stay a day away, and awards staff gave or changed by hand are left off it (votes kept; `confirm` set to True when winners are announced already, which stay shown until the new result is published). Voting opens and awards are published only once the season is over (final decided or end date passed). `vote-add` (an award and `winner`: Player or Team) and `vote-remove` set up the ballot before voting opens; `open` starts voting for a number of `hours`, `closing` moves the closing time, `close` (with `confirm` set to True; `reopen` can open it again) closes it now and counts it, also voting whose time has passed that the job has not counted (the winners are drafts for `publish`; no count is ever shown). The site's awards editor has the same, and the agents' tools |
| `/vote show\|cast` | Anyone with a verified gamertag asks; only a player on a team's roster of the season votes. `show` lists the awards open to your vote and who you chose (yours alone); `cast` votes on an `award` for a `candidate` picked from the award's own list (the autocomplete) or typed by name, among that award's players or teams, and the reply names the choice; it changes the vote, until voting closes. Opening voting posts in the events channel with a button to the site's ballot. Replies are only the caller's: no count is ever shown |
| `/admin roster add\|remove\|captain` | Commissioner or Sysadmin. A `team`'s roster once its draft is over or its season has started, as its page changes it: add a `player` (anyone with an account on no other team of the season; one who didn't sign up is added all the same, and the reply says so; not a free agent or a substitute; `joined`, in UTC, for one who has played for the team already: their games since then count for it), take one off with a `reason` (quit the season early, banned, removed by staff; `left`, in UTC, for one who left earlier), or make another of its players captain. The captain can't be taken off. Their games for the team still count for it. While the draft board still works, adding or taking off a player closes it for good: the description says so and the reply says so when it did. Unlocking the captains announces a paused draft only when it would reopen the board (no game reported, no roster changed). The agents' `add_player_to_roster`, `remove_player_from_roster` and `change_team_captain` |
| `/admin signup add\|edit\|withdraw\|allow` | Commissioner or Sysadmin. A player's season signup, as the season's Signups page does it: also after signups close (a late player), for a player with a gamertag, never for an imported season. `add` and `edit` take the `player` and a `season` (default: the next to start) and open the signup form (team name, would captain, wants draft help, the times they can play), empty for `add`, filled in for `edit`. `withdraw` is refused, with the reason, for a player already on one of the season's teams: the roster change comes first. `withdraw` asks `signup_again`: left out (false), the player can't sign up again this season (their own signup is refused on the site, by the Discord button and by `/signup`, with a plain message to ask a commissioner), only staff adding them back or `/admin signup allow` lifts it; true, they may sign up again. `reason` (optional, up to 300 characters) is shown to the player, in the message they are sent and in the refusals, as plain text; staff see it in the audit log and beside the player on the Signups page. The player is sent a private Discord message naming the season and what changed (not for an unannounced season or a player with no Discord linked: the reply says so). Each is in the staff audit log |
| `/admin lowpriority set\|list` | Commissioner or Sysadmin. `set` puts a player on Late League low priority for 1 to 50 games (0 takes them off it): the queue matches them only after every player who isn't, each game they play counts one off, and going on it from none forfeits a game (a loss, MMR and streak as one played). Changing the games left forfeits nothing more. The site's Late League page has the same, for staff |
| `/admin lateleague end\|cancel\|swap\|queue-add\|queue-remove\|queue-clear` | Commissioner or Sysadmin. `match` lists the active matches ("#12: A, B vs C, D"). `end` ends an active match with a `winner` (Home or Away): decided by staff, it counts as a game played, won and lost, with no box score, and moves its players' MMR as a vote-decided match does. `cancel` calls it off, and with `requeue` puts its players still in it back at the front of the queue (those banned excepted). `swap` moves two players of the match, `player` and `other`, to each other's side (both in it, on opposite sides). `queue-add` adds a player by the rules of joining (a gamertag, not in a match, not queued, not banned); `queue-remove` takes one off; `queue-clear` takes everyone off. Each holds the queue's lock, so none races the matchmaking tick. The site's Late League page has the same, for staff |
| `/admin strike give\|lift\|list` | Commissioner or Sysadmin. `give` records a strike with a required `reason` (up to 500 characters) and, optionally, a ban from the queue: `hours`, or `days` (up to a year), or `until_lifted` (one of them). A ban takes the player off the queue; while it holds they can't join (the button, `/queue join`, the site) and staff can't add them, and they are told when it ends (`<t:...:R>`) and why. `lift` lifts the bans in force on a player; `list` shows their strikes, newest first. A strike without a ban is a warning on record |
| `/admin rating adjust` | Commissioner or Sysadmin. Moves a player's Late League MMR by `change` (-500 to 500, never below 0 in total) for a required `reason`; kept as history. Their wins, losses and streaks are not touched |
| `/admin halo pull`, `/admin medals`, `/admin jobs list\|run\|pause`, `/admin claims list\|approve\|reject` | Sysadmin |

A yes/no option left out opens a modal that asks for it, the command's other answers kept: `/reschedule decide` without `approve` (Approve or Reject, with the notes), `/admin bracket create` without `double_elimination` (a checkbox), `/admin jobs pause` without `paused` (Pause or Resume). Given, the command runs as typed.

Free text left out opens a modal for it the same way, the match or claim picked in the command and kept: `/reschedule request` without `reason` (above), `/admin match report` without `match_id` (the Halo match ID, and the series game it replaces), `/admin match time` without `time` (starting at the match's time now), and `/admin claims reject` without `reason` (left empty, it is rejected with none).

## Paging, menus and decision buttons

- **Paging.** `/season standings|schedule|stats|grades|signups` and `/team roster` show 10 lines a page. With more, ◀ and ▶ under the reply page through the rest in place (the message is edited for everyone in the channel), and the footer says which page. `/season stats` and `/season grades` list every player that way, not only the top 10. `/search` needs none: its service gives at most 8 hits of each kind.
- **Menus.** A `/season` list has a menu of the latest seasons (as anyone sees them): picking one shows the same list for it. `/season stats` has a second menu for the stat. `/player profile|stats|commendations|history` has a menu to switch between those views of the same player. A season or team that isn't there any more (a click on an old message) gets a reply saying so, seen only by who clicked.
- **Approve and Reject.** `/reschedule pending` and `/admin claims list` put Approve and Reject under each of their first five items (a message holds five rows). Approve decides at once, as the command with `approve:true` does; Reject opens the decision modal with Reject picked (a reschedule, for the players' notes) or the rejection modal (a claim, for its reason). The role is checked on the click, as the commands check it.
- **Trades.** An offer is seen only by the two captains and staff, in Discord too. The other captain gets it in a private message, with Accept and Decline. Accepted, it is posted in the staff's trades channel (`Discord:StaffTradesChannel`, one only commissioners and sysadmins read; none set, staff decide on the site and by `/trade`) with Approve and Reject; Reject opens a modal for the notes. What comes of a trade is told in a private message to the captain who offered it (but of their own withdrawal), and to the one who accepted it once something else became of it. No message mentions anyone, or a role. A captain with no Discord linked, or whose private messages are closed, is sent nothing. Who may is checked on the click. Once dealt with, wherever and whenever that was, the message with its buttons says what came of it and loses them; so it does when a team gets another captain, which closes the team's open trades, or a team is no more. An approved trade is told in the draft channel, where the rosters' other moves are.

## Left on the site

These stay on the site, and the matching commands link to them:

- The draft board and custom seeds: a live board, which a command can't match. Draft picks also have the draft
  channel's menu.
- Season settings, editing availability, manual games, Excel, user management and merges, VOD review, the historical
  import and telemetry: large forms or file uploads.
- Sign-in, registration and password resets, the Halo sign-in code, and database backups: secrets don't belong in chat.

## Adding a command

1. Put the logic in an Application service the controller also calls. If a controller still holds the logic, move it
   (as `TeamPageService.GetMatchesAsync`, `HomeEventsService` and `RegionService` were).
2. Write a handler in `Commands/` that takes `IDiscordInteractionContext`. Call `DiscordCaller.Require` with the
   endpoint's roles before deferring, then `Defer` and `Reply` (`CommandReplies`).
3. Add a thin NetCord module that only wraps its context. Give it a `[SlashCommand]` group with `[SubSlashCommand]`
   methods, or join an existing group.
4. Register the handler in `Program.AddDiscordHandlers`, then add the command to `DiscordModuleRegistrationTests`,
   `DiscordTransportTests.Commands` and this page.

## User commands

Right-click a Discord user, Apps menu. They take the clicked user's linked site account and are not in `/help`, which lists slash commands only.

| Command | Does |
|---|---|
| Profile | `/player profile` for the clicked user. They need a site account with a gamertag |
| Pull games | `/player pull` for the clicked user's Xbox account. Player, Commissioner or Sysadmin |
| Set gamertag | A modal asks for the gamertag, then sets it through the service of the agents' `set_user_gamertag`, so the same rules refuse it. Sysadmin. The user's account is used, the one signed in with their Discord, or a new one is made for them (a placeholder linked to them is merged into it); a forced change of a gamertag is the Edit User page |

## Buttons in the chat's replies

When the bot answers a message (a channel mention or a DM), its reply may carry buttons:

- **Offered buttons.** The chat's `offer_button` tool adds a button under the reply that opens one of the bot's own flows: set the gamertag (a form), sign up for a season, set the signup details and times (a form), or join the matchmaking queue. A click is a new interaction, so the form opens as the first response, and the same handler as the announcement's button checks who clicked. The buttons come from the tool's own results, never from the reply's text, and a season's button is only for a season the asker may see whose signups are open.
- **Forms the chat makes.** When no existing form fits, the chat's `offer_form` tool asks for a form of its own: a title and 1 to 5 fields, each a short text (up to 100 characters), a paragraph (up to 300) or a choice of 2 to 10 options. A **Fill in** button goes under the reply. Only the person the reply answered can open it, and it waits 10 minutes, in Redis when Redis is set up. When they submit it, the answers are checked against the form (required fields, lengths, a listed choice) and posted as one message, shown as typed (Discord markdown escaped, no link previews, no pings), which the model then reads as their next turn and replies to. Each form is answered only once; if the chat refuses the answers (a reply already under way, a limit), the form is held again so they can send it later. Nothing runs straight from the answers: a change still goes through the model's tools and their Confirm. Turn forms off by setting `Chat:Forms` to `false` (they are on by default). The model is then never offered the tool, and a button already shown answers "Forms are turned off."
- **Confirm and Cancel.** In a DM, a reply that waits for the person's yes or no to a change has Confirm and Cancel buttons. A click answers as typing yes or no does (Confirm and Cancel go at once, so it is answered once; offered buttons stay); typing still works. Once the change is answered by typing, forgotten for a new question, or dropped (its model gone), the earlier reply's Confirm and Cancel are taken off it too, after the new reply is out. A click refused for now (another reply under way, the month's limit) leaves the change waiting, and the refusal brings Confirm and Cancel again.
