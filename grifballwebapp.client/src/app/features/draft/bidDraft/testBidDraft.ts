import type { BidDraftDto, BidPlayerDto } from '@api/models';

/** A player of a test's bid draft, no bid on them. */
export const bidPlayer = (personID: number, name: string, changes: Partial<BidPlayerDto> = {}): BidPlayerDto =>
  ({ personID, name, isCaptain: false, value: null, lowestBid: 10, highestBid: null, teamID: null, endsAt: null, ...changes });

/**
 * A test's bid draft of season 5: captains Cap (person 1, team 1) and Rival (person 2, team 2), and Ace (11), whom Cap bid 100 on,
 * Bee (12) and Cid (13, worth 595) up.
 */
export const bidDraft = (changes: Partial<BidDraftDto> = {}): BidDraftDto => ({
  seasonID: 5,
  settings: { draftType: 'Bid', budget: 600, teamSize: 4, minimumBid: 10, minimumRaise: 10, bidSeconds: 300, extraPicks: 1 },
  stage: 'Bidding',
  biddingEnded: false,
  onDeckCaptainID: null,
  now: new Date().toISOString(),
  teams: [
    { teamID: 1, captainID: 1, teamName: 'Reds', budget: 600, spent: 0, bidsOut: 100, left: 500, placesLeft: 2, highestNextBid: 490 },
    { teamID: 2, captainID: 2, teamName: 'Blues', budget: 600, spent: 0, bidsOut: 0, left: 600, placesLeft: 3, highestNextBid: 580 },
  ],
  players: [
    bidPlayer(11, 'Ace', { highestBid: 100, lowestBid: 110, teamID: 1, endsAt: new Date(Date.now() + 42_500).toISOString() }),
    bidPlayer(12, 'Bee'),
    bidPlayer(13, 'Cid', { value: 595, lowestBid: 595 }),
    bidPlayer(1, 'Cap', { isCaptain: true, value: 50 }),
    bidPlayer(2, 'Rival', { isCaptain: true }),
  ],
  ...changes,
});
