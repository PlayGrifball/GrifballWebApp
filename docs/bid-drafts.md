# Bid drafts

A season is drafted in turns (snake, the default) or by bids. Staff choose which in the season editor (Draft), until the draft
starts: once the captains are locked or a player is picked, the type stays. A snake draft works as it always has.

## The rules

They are the season's settings (`BidDraft.Rules`), and start as the league ran its 2025 bid seasons:

| Setting | Default | What it does |
|---|---|---|
| Money | 600 | Each captain's money, before their own value comes out of it |
| Team size | 4 | The captain and the players they buy |
| Lowest bid | 10 | On a player whose value isn't higher |
| Lowest raise | 10 | The least a bid adds to the last |
| Minutes a bid stands | 5 | Unbeaten this long, it wins the player. A player's time starts at their first bid, and each higher bid starts the full time over |
| Extra picks | 1 | Players nobody bought that each team may pick once the bidding is over |

- **Values.** Staff give each player and captain a value on the draft board, before the captains are locked. A captain's comes
  out of their money; any other player's is the lowest bid on them. None set: all the money, the season's lowest bid.
- **Bidding.** Locking the captains opens it: every player is up at once, and any captain may bid on any of them. The money of a
  captain's highest bids is held until they are beaten.
- **Places.** A captain keeps the lowest bid for each place they still have to fill, and can't have more highest bids than places.
- **Pausing.** Unlocking the captains pauses every open bid, also one whose time runs out in that moment: no one bids, and the open
  bids' time starts over once the captains are locked again; the board still shows them, and staff can take one away. A bid whose time was up before is sold first. The rules and the values
  change only while unlocked, and not to what the players bought and the open bids no longer fit. Changing the draft type clears the
  values and the bids, and copying another season's teams takes the bids and starts the bidding over.
- **The end.** The bidding ends once every team is full, by itself once no bid is open and no team with a place can pay for a player
  left, or when staff end it (not while a bid is open).
- **The players left.** After it, the captains pick them in turn for no money: the team with the fewest players first, then the
  captain who began with the most money, then the captains' order. Staff can't put a player on a team past its places either.
- **Staff** may bid for a captain, take a bid away, end the bidding and open it again, and still move or remove any pick. A player
  taken off a team is up again, and their price is the captain's to spend again; bidding that ended by itself (or
  with every team full) opens again if a team can pay for a player left, while bidding that staff ended stays ended until they
  open it again (`BidDraft.EndedByStaff`). A player with a bid on them who is made a captain has it taken away.
- **Merged accounts.** What a player is worth and the bid on them go to the account kept, but a captain's money stays what it was once
  the draft has started.

## Where it runs

- The draft board (`/season/{id}/draft`) shows each captain's money, each player's price and the players up, live
  ([Live updates](architecture.md#domain-events-and-live-updates): the draft's topic comes with the bids).
- On Discord, the draft channel gets the players up, one message a player with their highest bid
  and a button to beat it (edited as the bids go up), and each sale; `/draft` and `/admin draft`
  do the rest ([Discord commands](discord-commands.md)).
- The agents' tools: `get_bid_draft`, `place_bid` and staff's ([MCP server](mcp-server.md)).
- The team page and the season's teams show what each player was bought for (`TeamPlayer.WinningBid`).

## In the code

`BidDraft` (Domain, `League`) is the aggregate: the rules, the values, the highest bid on each player still up, and every rule about
money. A sold player is a pick of their team like any other, with its price, so the money spent is always what the rosters say.
`BidDraftService` changes it under the season's draft lock (`IDatabaseLocks.LockSeasonRowAsync`), so two bids are weighed one after
the other, each reading the draft again once it has the lock (`LockSeasonDraftAsync`): a context may have read it before. A player whose bid has stood its time is sold by the `draft-bids` job ([Background jobs](jobs.md)), and before any bid,
pause or end of the season's draft. Known: each bid pushes the whole board to everyone watching, not only what changed.
