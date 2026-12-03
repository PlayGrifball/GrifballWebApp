/** "1 player", "3 players". */
export function playerCount(count: number): string {
  return count === 1 ? '1 player' : `${count} players`;
}
