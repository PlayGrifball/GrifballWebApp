# Bid drafts

A season is drafted in turns (snake, the default) or by bids. Staff choose which in the season editor (Draft), until the draft
starts: once the captains are locked or a player is picked, the type stays. A snake draft works as it always has.

## The rules

They are the season's settings (`BidDraft.Rules`), and start as the league ran its 2025 bid seasons:

| Setting | Default | What it does |
|---|---|---|
| Money | 600 | What each team can spend, unless staff type another amount for it |
| Team size | 4 | The captain and the players they buy |
| Lowest bid | 10 | On a player whose value isn't higher |
| Lowest raise | 10 | The least a bid adds to the last |
| Minutes a bid stands | 5 | Unbeaten this long, it wins the player. A player's time starts at their first bid, and each higher bid starts the full time over |

- **Team money.** Staff type each team's money on the draft board, one box a captain, before the captains are locked. An empty box is the
  season's amount, and only those teams move when it changes; a number typed stays that number, also when it is the season's amount. It is never less than the team has spent and bid. The money is the team's (`Team.DraftMoney`): it stays through a change of captain,
  after which the board asks staff to check it (`Team.DraftMoneyToCheck`) until they save it or say it is right.
- **Values.** Staff give each player a value on the draft board, before the captains are locked: the lowest bid on them. It is never
  more than a team can bid first (its money, less the lowest bid for each other place it has to buy), or no one could bid on them. None set: the
  season's lowest bid. A captain has none. Staff can fill the empty ones from the last bid draft of the same league: half of the price paid then, down
  to a whole step of the season's lowest raise, never under its lowest bid and never over the most a team can bid first. The price paid shows
  beside it, also for a player who has left that team since (`FormerTeamPlayer.WinningBid`). They are shown before they are saved, and
  never go over a value that is set. For the captains there is only a hint: what their team had to spend then.
- **Bidding.** Locking the captains opens it: every player is up at once, and any captain may bid on any of them. The money of a
  captain's highest bids is held until they are beaten.
- **Places.** A captain keeps the lowest bid for each place they still have to fill, and can't have more highest bids than places.
- **Pausing.** Unlocking the captains pauses every open bid, also one whose time runs out in that moment: no one bids, and the open
  bids' time starts over once the captains are locked again; the board still shows them, and staff can take one away. A bid whose time was up before is sold first. The rules, the
  money and the values change only while unlocked, and not to what the players bought and the open bids no longer fit. Changing the
  draft type clears the money, the values and the bids, and copying another season's teams takes the bids and starts the bidding over.
- **The end.** The bidding ends once every team is full, by itself once no bid is open and no team with a place can pay for a player
  left, or when staff end it (not while a bid is open).
- **The players left.** Every one gets a team: after the bidding the captains pick whoever they want of them, in turn, for no money, until none are
  left, with no limit a team. Whose turn it is is worked out again after each pick: the team with the fewest players, then the one with
  the most money left, then the captains' order. Staff can pick for a captain who doesn't. The captain on deck, or
  staff, press Pick on a player's card (asked first: "Pick Ace for Reds?"; refused, staff's too, once that team's turn has passed), drag the player to the team, or use the draft channel's menus. Someone who signs up meanwhile joins them, and the
  draft channel says again who is on deck. While the players are up for bids, not even staff put a player on a team past its places.
- **Late signups.** Someone who signs up while players are left over joins them. Someone who signs up once the draft is over (staff add
  them, as signups close by the draft's start) doesn't reopen it, nor the bidding, and is never up for bids nor picked in it, also when
  staff reopen the draft: staff put them on a team with Change roster.
- **A withdrawn signup** (staff's) takes the bid on the player and their value away: the team has the money and the place again, the
  player's message on Discord says so, and the bidding ends if no one can bid on who is left. No one not signed up is ever sold.
- **A trade** ([rosters](architecture.md)) can happen once the season has started, also while the bidding runs. An approved one ends the
  draft, and so the bidding: the open bids are taken away. What was paid stays with the team that paid it, on its record of the player who
  left; the traded player has no price on their new team.
- **Staff** may bid for a captain, take a bid away, end the bidding and open it again, and still move or remove any pick. A player
  taken off a team is up again, and their price is the captain's to spend again; bidding that ended by itself (or
  with every team full) opens again if a team can pay for a player left, while bidding that staff ended stays ended until they
  open it again (`BidDraft.EndedByStaff`). A player who is made a captain has the bid on them and their value taken away.
- **Merged accounts.** What a player is worth and the bid on them go to the account kept, unless it is on a team (no bid) or captains one (no
  bid, no value). No team's money changes.
- **Undoing a merge** (`UserMergeAuditService.Undo`) puts a bid back as it was, but its time starts over (as when the captains are
  locked again), under the season's draft lock: no sale of it happens at once because its old end time has long passed. A merge that
  is refused after the draft locks are held, because a sale finished meanwhile, throws `MergeRacedException` (not
  `MergeConflictException`, which callers take to mean nothing changed): the rollback is left to whoever began the transaction.

## On the draft board

- **Order.** A captain sees their own team's highest bids first, then the open bids by the time left, then the players without a
  bid by name; staff and visitors the same without the first group. The cards are put in that order again only while nothing on the
  board is being touched or typed in (a finger down, a bid's box with the focus, a question open), so none jumps under a finger. A number typed and left stays in its box and holds nothing up.
- **Search.** A box finds a gamertag among the players listed.
- **The question.** A bid isn't sent at once: "Bid 120 on Ace?" with Bid and Cancel and what is left afterwards (Enter in the box
  asks, the focus goes to Bid, Escape cancels). The question follows the board: when the bid can no longer be made it says why
  and Bid is off. After a bid the number in the box is held while the box has the focus.
- **Lead lost.** A captain whose team loses the lead on a player sees a notice at once, wherever they are on the board (announced to
  screen readers): the player, the new bid, the time left, and a button to the player's card. It goes when dismissed or when the
  team leads again. On Discord the bot sends that captain a private message (`DraftOutbidHandler`, outbox kind `draft.outbid`, one
  group per season, player and captain so it never waits for the draft channel's queue): "You've been outbid on Elite Eli: 350 by
  Caboose42's Crew", when it is won (a relative time), what they have left, and the same Bid button as the draft channel's message.
  An edit alerts no one, so each time is a new message and the earlier one for that player is deleted. Once the player is sold, the
  bid is taken away or the captain leads again, the last message is edited to say so and loses its button. Only the captain
  outbid; nothing for a bid staff take away, while the draft is paused, or when the bid's time is already up; nothing for a captain
  with no Discord linked or closed private messages (no retry). In a burst of bids on one player only the newest message queued is sent.
- **The team's money** (left, places, highest next bid) stays in view while scrolling on a phone.
- **Before the captains are locked,** staff see what doesn't fit, in numbers ("38 players for 42 places", no captains, a team with
  less money than the lowest bid for each of its places, a team whose new captain's money wasn't checked, and the players whose value no team
  can pay for, by name); locking is still allowed.

## Where it runs

- The draft board (`/season/{id}/draft`) shows each team's money, each player's price and the players up, live
  ([Live updates](architecture.md#domain-events-and-live-updates): the draft's topic comes with the bids).
- On Discord, the draft channel gets the players up in menus with a line of each one's stats, one message a player with their highest bid
  and a button to beat it (edited as the bids go up), and each sale; `/draft` and `/admin draft`
  do the rest ([Discord commands](discord-commands.md)).
- The agents' tools: `get_bid_draft`, `place_bid` and staff's ([MCP server](mcp-server.md)).
- The team page and the season's teams show what each player was bought for (`TeamPlayer.WinningBid`).

## In the code

`BidDraft` (Domain, `League`) is the aggregate: the rules, the teams' money, the values, the highest bid on each player still up, and every rule about
money. A sold player is a pick of their team like any other, with its price, so the money spent is always what the rosters say.
`BidDraftService` changes it under the season's draft lock (`IDatabaseLocks.LockSeasonRowAsync`), so two bids are weighed one after
the other, each reading the draft again once it has the lock (`LockSeasonDraftAsync`): a context may have read it before. A player whose bid has stood its time is sold by the `draft-bids` job ([Background jobs](jobs.md)), and before any bid,
pause or end of the season's draft. Known: each bid pushes the whole board to everyone watching, not only what changed.
