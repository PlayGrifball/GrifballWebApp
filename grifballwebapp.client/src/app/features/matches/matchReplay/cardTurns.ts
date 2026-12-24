/**
 * Turns at the graphics card. A Spartan, the ball and the full court each send it their pictures and have it make their
 * shaders. Two at once do not go faster: the card takes one thing after another, and while it is at the one's shaders,
 * the page stands still for seconds in the middle of sending the other's pictures. So each has the card to itself.
 */
export type CardTurn = <T>(work: () => Promise<T>, first?: boolean) => Promise<T>;

/** Turns at one card: `work` begins when nobody else is at it, before all others that wait when it is `first`. */
export function cardTurns(): CardTurn {
  const waiting: (() => void)[] = [];
  let busy = false;
  return async (work, first = false) => {
    if (busy) await new Promise<void>(go => { if (first) waiting.unshift(go); else waiting.push(go); });
    busy = true;
    try {
      return await work();
    } finally {
      // Handed on at once: nobody new comes between
      const next = waiting.shift();
      if (next) next();
      else busy = false;
    }
  };
}
