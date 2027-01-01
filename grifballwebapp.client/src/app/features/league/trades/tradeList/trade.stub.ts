import type { TradeDto } from '@api/models';

/** A trade for tests: Sarge of the Reds offered for Church of the Blues. */
export function trade(over: Partial<TradeDto> = {}): TradeDto {
  return {
    tradeID: 7, seasonID: 2, seasonName: 'Winter', status: 'Offered', offeredAt: '2026-10-25T17:00:00Z', answeredAt: null, decidedAt: null, staffNotes: null,
    whyNotPossible: null, canAnswer: false, canDecide: false, canWithdraw: false,
    team: { teamID: 10, teamName: 'Reds', playerUserID: 1, player: 'Sarge' },
    otherTeam: { teamID: 20, teamName: 'Blues', playerUserID: 2, player: 'Church' },
    ...over,
  };
}
