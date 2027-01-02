# MCP server

The site runs an [MCP](https://modelcontextprotocol.io) server, so AI agents such as Claude Code or Claude Desktop can work
with the platform directly. It is at `/api/mcp` on each environment (for example `https://grifball.xyz/api/mcp`), and uses
streamable HTTP in stateless mode, so any API pod answers any request. The code is in `GrifballWebApp.Server/Mcp`, and the
tools are in `GrifballWebApp.Application/Tools`.

The tools aren't the MCP server's own. They are one set for every host:

- the MCP server, which serves them all;
- the Discord bot's chat, which gets `GrifTools.Chat` in a channel and `GrifTools.PrivateChat` in a DM (see [The chat hosts](#the-chat-hosts));
- the site's chat (`ChatHub`), which gets `GrifTools.PrivateChat`: the chat tools and staff's, each for its roles.

## Signing in

A client signs in with a **personal access token**, and acts as the user who made it, with that user's roles as they are
at the time of each call. Everything it reads or does shows up as that user.

- Make a token on your profile page, under Access tokens. The site shows it once. It lasts 1 to 365 days (90 by default),
  and you can have up to 10.
- A token's **scope**, chosen when it is made, says where it works: the MCP endpoint, the REST API, or both (see
  [API tokens](api-tokens.md) for calling the REST API with one). A token made before scopes existed is MCP only. The
  scope can't be changed after: make a new token instead. A token whose scope doesn't allow the endpoint it's sent to is
  refused with 401, saying so.
- A token can be **read-only**, chosen when it is made: on MCP, only tools that don't change data (`ChangingData`) or
  queue a pull from Halo (`QueuesHaloPull`, which saves games it finds); on the REST API, only `GET` and `HEAD`.
- Whatever its scope or read-only flag, a token may never make, list or revoke a token, change the account's email or
  linked logins, or delete the account: those stay the browser's own. Merging accounts (`decide_gamertag_claim`'s
  approve, `merge_users`, `merge_duplicate_user`) and undoing a merge are allowed: every merge is audited and can be
  undone on the User Merges page. Resetting the password is different and is allowed with a token: the one-time reset
  link's own token in the request body is the real boundary there, not who is sending the request.
- The browser's sign-in cookie doesn't open the MCP endpoint, but it does reach every REST endpoint a token can (and
  more: the ones no token may ever call, above) - the cookie is a signed-in browser, not a narrower surface.
- A `grif_` token that's unknown, revoked or expired, or whose scope doesn't allow the endpoint it's sent to, is
  refused with 401 on every endpoint, including an anonymous read: it's never silently treated as no token at all.
- Revoke a token on the same page. It stops working at once, on every pod: nothing caches it, so every call looks it up fresh.
- Only the token's SHA-256 is kept, with its scope and read-only flag, in Identity's user tokens (`Auth.UserTokens`,
  login provider `Grifball.AccessToken`).
- A call signed in by a token is logged with the token's own ID and name, never its secret.

To add it to Claude Code:

```sh
claude mcp add --transport http grifball https://grifball.xyz/api/mcp --header "Authorization: Bearer grif_..."
```

## Tools

The tools show no more than the site shows the caller (signed out, for most; staff's tools are for staff, below). All of
them only read, except staff's actions (below) and the pull tools (`pull_season_match_games`, `pull_xbox_account_games`). They queue a page's pull from Halo
(a season match's, an Xbox account's), a background job that saves the games it finds. Only players, commissioners and sysadmins may use them, as on the pages (see [Roles](#roles)). They are marked
as not read-only, so MCP clients ask before calling them. They never change or delete anything. Tools take IDs: `search` finds players, teams and seasons by name, and `list_seasons` lists seasons. A season tool
called without a `seasonID` uses the running season, else the one that ended last (`get_season_signups`: the next to
start), as the slash commands do; a player tool called without a `userID` uses the caller. A season not announced yet,
its teams and its matches are no such thing to anyone but a commissioner or sysadmin; the Discord bot's chat answers in
the channel, so it uses the public view whoever asks (`ToolCaller.InPublic`, #435).

| Tool | What it returns |
| --- | --- |
| `who_am_i` | Your user ID, gamertag and roles |
| `search` | Players, teams and seasons matching a name or year |
| `list_seasons` | The seasons and who won them, 10 to a page |
| `get_season` | A season's summary and champions |
| `get_season_standings` | Each team's record |
| `get_season_schedule` | Scheduled and unscheduled matches |
| `get_season_player_stats` | Each player's stats, or one team's |
| `get_season_grades` | Players' totals, per-minute rates and letter grades |
| `get_season_signups` | Who signed up |
| `get_season_availability` | The times a season's matches can be played, in league time (US Eastern) (the next season to start by default; `/availability show` too) |
| `suggest_draft_picks` | The draft's suggested picks for a team (the one on deck by default; the next season to start), each with its score and why |
| `get_bid_draft` | A bid draft as its board shows it: the rules, each team's money, and the players still up with their highest bids (the next season to start by default) |
| `get_season_bracket` | The playoff bracket |
| `get_season_rules` | A season's rules as Markdown, with the link to the page (staff also get a draft, marked); none yet says so ([season rules](season-rules.md)) |
| `get_team` | A team's season, record, titles and roster |
| `get_team_matches` | A team's matches and results |
| `get_team_history` | A franchise's seasons, records and titles |
| `get_team_vods` | Videos of a team's matches |
| `list_season_trades` | A season's approved trades; its offers too, to the two teams' captains and staff |
| `get_team_trades` | A team's trades, and for its captain the players to offer and ask for |
| `get_player` | A player's profile and career stats |
| `get_player_commendations` | A player's medals |
| `get_player_history` | A player's teams by season |
| `get_player_vods` | Videos a player is in |
| `get_player_rank` | A player's all-time leaderboard ranks |
| `get_season_match` | A season match, its result and its games |
| `suggest_match_times` | The best times for a season match from its season's timeslots, each with its warnings and how many players can play |
| `get_game` | A recorded Halo game's teams, players and medals |
| `get_leaderboards` | The all-time leaderboards |
| `get_upcoming_events` | Current and upcoming signups, drafts and seasons, soonest first (the home page's calendar; `/events` too) |
| `get_queue_status` | How many are in the Late League queue, and whether you are in it or in a match (`/queue status` too) |
| `get_my_account` | Your region, gamertag claims and linked sign-ins (`/me`); refused in a Discord channel, as `/me`'s replies are only for you |
| `get_site_link` | A link to a page of the site (a season, team, match, game, profile, leaderboards, Late League), from the IDs the other tools give |
| `get_player_image` | The address of a player's Spartan headshot, Halo emblem or gamer picture, when the site has stored it; the chats show it as a picture |
| `list_late_league_seasons` | Late League's seasons |
| `get_late_league_season` | A Late League season's player stats |
| `get_recent_games` | A player's latest Grifball custom games as the site saved them, each with the player's outcome and its Waypoint link (`/matches` shows the same) |
| `pull_season_match_games` | Queues the pull of a season match's players' games from Halo (players and staff; `/match pull` too) |
| `pull_xbox_account_games` | Queues the pull of an Xbox account's recent games from Halo (players and staff; `/player pull` too) |
| `get_current_time` | The time now, in UTC and as Unix seconds |
| `list_slash_commands` | The Discord bot's slash commands with what each does (the bot's own host only; the list `/help` shows) |
| `offer_button` | A button under the Discord bot's reply that opens its set-gamertag form, signs up for a season, opens the signup details form or joins the queue (the bot's own chat only: not on the MCP server, which shows no reply) |
| `offer_form` | A form the Discord bot's chat makes (1 to 5 short text, paragraph or choice fields) behind a Fill in button for the asker only; the answers come back as their next message (the bot's own chat only, not on the MCP server; off when `Chat:Forms` is `false`) |

### Staff's tools

The MCP server lists these to the roles each names alone, as their pages and `/admin` are; the Discord bot's chat, which
answers in a public channel, doesn't get them. They call the same services as the pages and `/admin`. The actions are
marked as changing data (not read-only, destructive), so MCP clients ask before calling them, and a service's refusal
(a match already reported, a claim decided) is the tool's error, with the reason the site gives. Jobs and schedule runs
reach Infrastructure through Application ports (`IJobControl`, `IScheduleRecommendationRuns`); what a staff tool records as
done by someone (a schedule applied, a job paused) is the token's user name (`ToolCaller.Name`), as the site records it.

| Tool | Roles | What it does |
| --- | --- | --- |
| `get_commissioner_dashboard` | Commissioner, Sysadmin | A season's stage, counts and checklist (the running one unless named), what waits for staff, pending reschedules, overdue matches, seasons that won't be public by their signups, the season's roster changes and teams short a player, and staff's latest changes |
| `list_pending_gamertag_claims` | Sysadmin | The claims waiting for a decision, of one kind or every kind, with the user approving each would merge it into |
| `list_duplicate_users` | Sysadmin | Possible duplicate users, as the claims page lists them |
| `list_user_merges` | Sysadmin | The merges of users, newest first, with their IDs |
| `list_waiting_trades` | Commissioner, Sysadmin | The trades both captains agreed to, waiting for a decision |
| `decide_reschedule` | Commissioner, Sysadmin | Approves or rejects a reschedule request |
| `decide_trade` | Commissioner, Sysadmin | Approves a trade both captains agreed to, and both players change teams, or rejects it; not by someone who is part of it |
| `offer_trade` | Player, Commissioner, Sysadmin | A team's captain offers one of their players for another team's |
| `answer_trade` | Player, Commissioner, Sysadmin | The other captain accepts or declines it |
| `withdraw_trade` | Player, Commissioner, Sysadmin | The offering captain takes it back, until it is decided |
| `report_season_match_game` | Commissioner, Sysadmin | Reports a Halo game as one of a season match's games |
| `forfeit_season_match` | Commissioner, Sysadmin | Home, away or both forfeit |
| `undo_season_match_result` | Commissioner, Sysadmin | Undoes a match's result |
| `set_season_match_time` | Commissioner, Sysadmin | Schedules a match, in UTC |
| `generate_season_matches` | Commissioner, Sysadmin | Makes a season's matches (refused once one is played) |
| `create_season_bracket` | Commissioner, Sysadmin | Makes the playoff bracket (refused once it's played) |
| `get_season_awards`, `suggest_season_awards` | Commissioner, Sysadmin | A season's awards as staff see them (drafts too), and what its leaders could be given under past award names |
| `give_season_award`, `change_season_award`, `remove_season_award`, `publish_season_awards`, `withdraw_season_awards` | Commissioner, Sysadmin | Give, change and remove a season's awards (drafts only staff see), and publish them or take them back |
| `get_season_award_voting` | Commissioner, Sysadmin | A season's award voting as staff set it up (its awards, stage and closing time), never a count |
| `set_up_award_voting`, `remove_award_from_voting`, `open_award_voting`, `change_award_voting_close`, `close_award_voting`, `reopen_award_voting` | Commissioner, Sysadmin | Put awards to the players' vote, open it with a closing time, change that time, close it and count it (the winners become drafts) |
| `get_award_voting` | Anyone signed in | The awards open to the caller's vote and their own choices (private chats only: theirs alone) |
| `seed_season_bracket` | Commissioner, Sysadmin | Seeds the bracket by the standings |
| `set_captains_locked` | Commissioner, Sysadmin | Locks or unlocks the draft's captains |
| `set_draft_settings` | Commissioner, Sysadmin | How a season is drafted (in turns or by bids), and a bid draft's rules |
| `set_team_money` | Commissioner, Sysadmin | A team's money in a bid draft (none given: the season's amount) |
| `set_player_value` | Commissioner, Sysadmin | What a player of a bid draft is worth: the lowest bid on them |
| `fill_player_values` | Commissioner, Sysadmin | What the league's last bid draft paid for the players with no value, and the value that makes (half); with `save`, it becomes their value |
| `place_bid` | Player, Commissioner, Sysadmin | A bid on a player: a captain's own, or staff's for a captain (this server alone: the chats give a player no tool that changes data) |
| `remove_bid` | Commissioner, Sysadmin | Takes the highest bid on a player away |
| `set_bidding_ended` | Commissioner, Sysadmin | Ends a bid draft's bidding, or opens it again |
| `publish_season_rules` | Commissioner, Sysadmin | Publishes a season's rules, or takes them back to a draft (they are written on the site) |
| `add_player_to_roster` | Commissioner, Sysadmin | Puts a player on a team once its draft is over or its season has started, now or since an earlier time of the season; one who didn't sign up is added all the same, and the answer says so; while the draft board still works this closes it for good, which the answer says |
| `remove_player_from_roster` | Commissioner, Sysadmin | Takes a player off a team, with why (quit, banned, removed), now or since an earlier time; their games for it still count for it; while the draft board still works this closes it for good, which the answer says |
| `change_team_captain` | Commissioner, Sysadmin | Makes another of a team's players its captain |
| `get_player_signup` | Commissioner, Sysadmin | A player's signup for a season as staff see it, with every timeslot the season offers (a player with no signup gets none checked), and whether staff said they can't sign up again this season (`cannotSignUpAgain`, with `blockReason`); adding them back lifts it |
| `add_season_signup` | Commissioner, Sysadmin | Adds a signup for a player with a gamertag, also after signups close; never for an imported season |
| `change_season_signup` | Commissioner, Sysadmin | Corrects a signup's team name, will captain, needs drafting help and timeslots |
| `withdraw_season_signup` | Commissioner, Sysadmin | Withdraws a signup, choosing whether the player can sign up again this season (`canSignUpAgain`, false by default) and giving an optional `reason` the player sees; refused, with the reason, for a player already on a team |
| `allow_season_signup` | Commissioner, Sysadmin | Lets a player who can't sign up again sign up again, without adding a signup |
| `decide_gamertag_claim` | Sysadmin | Approves or rejects a gamertag claim |
| `reopen_gamertag_claim` | Sysadmin | Takes a claim's rejection back: it's pending again |
| `set_user_gamertag` | Sysadmin | Sets a user's gamertag by site user ID or Discord ID, with the rules a verification follows (a player proves theirs: `/verify`). A Discord user with no account gets one made (give `discordUsername`), or takes over the account signed in with their Discord or a placeholder linked to them |
| `merge_duplicate_user` | Sysadmin | Merges a placeholder into the user it duplicates, as the claims page does (audited) |
| `dismiss_duplicate_user` | Sysadmin | Says a suggested pair are different players |
| `merge_users` | Sysadmin | Merges one user into another with the merge page's transfers (audited) |
| `undo_user_merge` | Sysadmin | Puts back what a merge changed |
| `pull_halo_game` | Sysadmin | Pulls one Halo game's stats; refused when Halo has no such team game |
| `refresh_medals` | Sysadmin | Downloads Halo's medals, once (refused once they're downloaded) |
| `get_schedule_recommendation` | Commissioner, Sysadmin | A season's latest schedule recommendation, and whether one is being worked out |
| `run_schedule_recommendation` | Commissioner, Sysadmin | Starts working one out (a background job) |
| `apply_schedule_recommendation` | Commissioner, Sysadmin | Schedules the matches as one suggests |
| `list_jobs` | Sysadmin | The background jobs and their state |
| `run_job` | Sysadmin | Runs a job now |
| `set_job_paused` | Sysadmin | Pauses or resumes a job's schedule |

The tools that call Halo themselves (`pull_halo_game`, `refresh_medals`, `report_season_match_game`) carry `[ToolReachesHalo]`, so
the MCP server marks them open-world, as it does the pulls players queue.

A refusal the model can act on (no such season, say) is a `ToolException`. The MCP server returns it as a tool error with
its reason, as it does a service's refusal the site answers with a 4xx (`GlobalExceptionHandler.Expected`). The chat hosts return it as the tool's result, `Refused: …`. Any other error's details stay in the server's
logs.

## The chat hosts

Both chats run through one service, `GrifChat` (`GrifballWebApp.Application/Chat`), written against Microsoft.Extensions.AI
alone. A host keeps the conversation, passes the caller and its `ChatHost`, and shows the streamed reply. `GrifChat` does the rest:
- the instructions: the lines every host shares, between the host's own first and last line;
- the history: the conversation's last 25 messages (`GrifChat.HistoryLimit`), each cut to 4000 characters;
- the tools: `GrifTools.AIFunctions` with a scope factory (each call runs in a scope of its own, so a tool never shares a
  `DbContext` with the host), the caller (`ToolCaller`, `InPublic` as the host says) and `GrifTools.Chat`;
- the tool calls: it calls the tools the model asks for (`UseFunctionInvocation`) until it answers;
- the limits, for every host: `GrifChat.Start` takes the history and the question and builds the conversation itself, so no
  host can skip them:
  - a question of 2000 characters at most (a Discord message's limit);
  - `ChatLimits`, per asker (`ChatLimits.Asker`: the site user when there is one, so their questions count alike on the site
    and in Discord; else a Discord account, or a signed-out address, an IPv6 one by its /64):
    - one reply at a time; the slot is freed the moment the asker stops waiting, however long the reply takes to wind down;
    - 10 questions a minute for a site user, 5 for anyone else;
    - at most `Chat:MaxReplies` replies under way at once, every asker's together. The default is 1, as the model answers
      one at a time (`OLLAMA_NUM_PARALLEL=1`). A question beyond it is refused at once ("busy, try again shortly"), not left
      to wait out its timeout;
    - counted on each process;
  - each host's timeout, 2 minutes for all of them: the one model, answering one reply at a time, can't be held.
  A refusal is a `ChatRefusedException` the host shows. Refused questions never reach the model's history:
  - Discord keeps no refused question;
  - `GrifChat.WithoutRefusals` leaves the chat's refusals and the questions they refused out of any history (a DM's is the
    channel itself).

The models are `IChatClientFactory`'s, which Infrastructure registers (`ChatClients`): `Chat:Models` when it lists any
(each one's ID, name, provider, model, roles, `SignedIn` and price), else Claude Haiku for anyone signed in (a site user,
or a Discord account linked to a real site account, gamertag or not, not a historical import's placeholder), Sonnet and
Opus for sysadmins to pick instead, with `Anthropic:ApiKey` set, then the Ollama model (`Ollama:Model`, default
`llama3.1:latest`, at `Ollama:Url`) for anyone, signed in or not.
A model with `EveryTool` (the Claude defaults) gets every tool the caller's roles allow, as the
MCP server gives them (in a Discord channel without staff's tools: its replies are public); the others keep the chat's short list, which a small model picks from
better. `GrifChat` chooses one per question: the one asked for, else the user's choice (`ChatChoice`, kept from the site's picker
for their Discord DMs too), else the first their roles and sign-in state allow; a Discord channel always uses the first
model anyone open to their own sign-in state may use (never `Roles` alone, whoever asks: no Sonnet or Opus there, and no
choice read). A paid model's reply is always for a signed-in caller's own account, charged to it whatever the host (a
channel and a DM included), so nothing is ever uncapped: it is priced from its usage and added to the user's month (`ChatMonth`); past `Chat:MonthlyLimit` (10 US dollars)
the paid models refuse them until the next month. The limit can be overshot by a bounded amount: each process (a
backend replica, the Discord bot) reads what is left as a reply starts, so replies started at the same moment in several
processes can each spend up to it, and a reply makes at most `ChatModel.MaxModelCalls` calls of at most its model's
`MaxOutputTokens`, stopping once its own cost reaches what was left (reserving spend across processes would take a
database reservation per reply). Anthropic's own spend limits (a workspace's or the organization's monthly limit set in its console, or the usage
tier's cap) are said as a refusal too (`AnthropicSpendLimit`, `GrifChat.ProviderLimitReached`), not as a failure: the one cap
counted across every environment. Each call to Claude asks for Anthropic's prompt cache (`AnthropicPromptCache`: automatic
caching, five minutes), so a reply's tool rounds and a conversation's follow-ups read the tools, instructions and
conversation so far at a tenth of the input price; the spend counts the cache's reads and writes at their own prices. Each model is one client for the process, over an HTTP client with no
timeout of its own (a cold model on the CPU can take minutes to start answering): the host's timeout decides. With no
model configured both chats answer that the chat is unavailable. The Helm chart sets both, for its own Ollama (`ollama.enabled`) or an existing one (`ollama.external.url`;
[the chart's README](../charts/grifballwebapp/README.md#chat-model-ollama)). Development's appsettings point at
Ollama's own port on localhost.

### The chats' telemetry

`ChatModel` builds each model's client once for the process: the factory's client for it, under Microsoft.Extensions.AI's OpenTelemetry
(the GenAI semantic conventions), under the function invocation that calls the tools. Its ActivitySource and Meter are
`GrifballWebApp.Chat` (`ChatModel.SourceName`), which the app's tracing and metrics export:

- spans: `orchestrate_tools` per reply, under it `chat {model}` per call to the model (its token counts in
  `gen_ai.usage.input_tokens` and `gen_ai.usage.output_tokens`, its errors) and `execute_tool {tool}` per tool call (its time,
  an exception's type, `grif.tool.outcome`: `ok`, `refused`, `canceled` (the reply was: the asker stopped waiting, or it took
  too long) or `failed` (any other exception, a tool's own timeout too), and for a failure `grif.tool.error.type`, its own
  type). They are in the trace the reply started in: the hub call's on the site (though the reply streams after the call
  returns), or the `Discord message` span (`GrifballWebApp.Discord`) for a message the bot answers. A reply's span starts
  before the lookup of the message it replies to, so it covers it, but is only recorded once that message is known to be the
  bot's (`discord.answered`): a reply between others exports nothing, nor does the lookup's call. A failed lookup, or a reply
  cut short (it took too long), makes the span an error. The HTTP client's span of the call to Ollama is under its `chat` span;
- metrics: `gen_ai.client.token.usage` and `gen_ai.client.operation.duration` per call to the model, and
  `gen_ai.client.operation.time_to_first_chunk` and `time_per_output_chunk` for the streamed replies;
- logs: a line per tool call (`GrifTools`: the tool, its outcome, its time and the user ID), and a failing tool's exception
  (the function invocation's error log).

What people wrote (questions, answers, the instructions, tools' arguments and results, and a failing tool's message, which
may quote its arguments: the span and the error log get a `ToolFailedException`, the failure's type and stack alone) is left
out of all of them. Set `Chat:Telemetry:SensitiveData` to `true` to put it in for debugging; the default, false, wins over
`OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT`, and any other value is false, with a warning. Neither Ollama's server nor
OllamaSharp has telemetry of its own: OllamaSharp reports the token counts Ollama returns (`prompt_eval_count`, `eval_count`) as
the reply's usage, which the spans and metrics read.

A small local model picks worse from a long list, so the chats get `GrifTools.Chat`, the questions people ask most. The MCP
server's clients get every tool.

- **The Discord bot** (`MessageCreateHandler`): the caller is the author's linked site account, with its roles
  (`DiscordCaller.AsToolCaller`).
  - An author with no linked account is `ToolCaller.Anonymous`. They can use every tool that isn't about "you", and those
    that are refuse and ask them to name the player.
  - In a channel (a mention, or a reply to the bot; `ChatHost.Discord`) it is `InPublic`: the public's view of seasons, and
    `GrifTools.Chat` with no staff tools. The conversation is kept in `DiscordMessages`.
  - In a DM (every message, no mention needed; `ChatHost.DiscordDirect`) it is private, as the site's chat is: the author's
    roles decide which seasons they see, and they get `GrifTools.PrivateChat`, staff's tools too, each for its roles. The
    conversation is the DM channel's own, read from Discord, and nothing of a DM is kept in `DiscordMessages`, so what staff
    see in private never reaches a channel's reply.
  - The bot's instructions have it write times in UTC, as the tools give them. A small model can't reliably turn ISO times into
    Discord's epoch timestamps.
- **The site's chat** (`ChatHub` at `hub/ChatHub`, the `/chat` page, `ChatHost.Site`): the reply streams to the browser over
  SignalR, as `ChatChunkDto`s: the answer's text, and what the chat is doing meanwhile ([Status line](#status-line)).
  - The caller is the signed-in user with their roles. Signed out, it is `ToolCaller.Anonymous`, as for a Discord author with
    no linked account.
  - The reply is the user's alone, so it isn't `InPublic`: staff see seasons not announced yet, as the site shows them. It gets
    `GrifTools.PrivateChat`: the chat tools and staff's (`GrifTools.Staff`, [Staff's tools](#staffs-tools)), each for its roles
    as the MCP server gives them, so a player gets none of staff's and a commissioner or sysadmin gets theirs. Its instructions
    have it use a tool that changes data only when the person asks for that change.
  - The browser keeps the conversation (the tab's `sessionStorage`) and sends it with each question. The server keeps none.
  - The roles are the user's now, checked for every call (`HubUser`, [architecture.md](architecture.md#signalr-hubs-and-sessions)):
    a role lost is a tool lost at once.
  - The hub takes a message of up to `ChatHub.MaximumReceiveMessageSize`: a question and the history the server reads, every
    character at its costliest in JSON (6 bytes). The page sends no more, so a long conversation is answered, never dropped.

### Status line

A reply can take most of a minute, so the text chats say what they are doing until the answer comes (`ChatStatus`, told
through `ChatReply.OnStatus`): `Hmm, thinking…`, then a fixed line for each tool called (`Looking up seasons…`,
`Checking the standings…`; `Working on it…` for one with none). Never a tool's arguments or result, nor the model's
thinking, and never part of the conversation. The site shows it in the bubble its answer will fill. The Discord bot puts it in its reply, in
small text, once the reply has taken a second (`MessageCreateHandler.StatusDelay`), and edits it only when the line changes.
Voice replies say nothing of it.

## Adding a tool

A tool is a public method with a `[Description]` on a class in `GrifballWebApp.Application/Tools`, and each of its
parameters has a `[Description]` too. Its name is the method's name in snake_case. It calls the same service as the
controller for that page and returns its DTO. A class whose constructor takes a `ToolCaller` gets the signed-in user. A new
class is listed in `GrifTools.ReadOnly`, in `GrifTools.QueuingHaloPulls` if it queues a pull from Halo, or in
`GrifTools.ChangingData` if it changes the league's data (staff's actions). A tool that chats
should have is named in `GrifTools.Chat`. `GrifToolsTests` checks the descriptions and names.

## Roles

A tool only some roles may use has `[ToolRoles(...)]` on its method or class, naming the roles its site endpoint allows. Any one of
them will do. A caller without one doesn't get the tool:
- `GrifTools.AIFunctions` leaves it out of a chat's tools, so an anonymous Discord user never sees it.
- The MCP server leaves it out of the user's tool list, and refuses a call to it anyway.
- The tool also checks itself (`ToolCaller.Require`, or `ToolCaller.RequireRolesOf()` for its own `[ToolRoles]`), so a
  host's filtering can't be the only guard.
