import { cardTurns } from './cardTurns';

describe('cardTurns', () => {
  /** Work that says when it begins and ends, which is when the spec says. */
  const works = () => {
    const said: string[] = [], ends = new Map<string, () => void>();
    const work = (name: string) => () => new Promise<string>(done => {
      said.push(`${name} begins`);
      ends.set(name, () => { said.push(`${name} ends`); done(name); });
    });
    const turns = async () => { for (let i = 0; i < 10; i++) await Promise.resolve(); };
    return { said, work, end: async (name: string) => { ends.get(name)!(); await turns(); }, turns };
  };

  it('gives one after another the card, in the order they came, and the court before all that wait', async () => {
    const { said, work, end, turns } = works(), turn = cardTurns();
    const one = turn(work('one')), two = turn(work('two'));
    void turn(work('three'));
    void turn(work('court'), true);
    await turns();
    expect(said).toEqual(['one begins']);

    await end('one');
    expect(await one).toBe('one');
    expect(said).toEqual(['one begins', 'one ends', 'court begins']);
    await end('court');
    await end('two');
    expect(await two).toBe('two');
    await end('three');
    expect(said.filter(line => line.endsWith('begins'))).toEqual(['one begins', 'court begins', 'two begins', 'three begins']);
    // Free again
    void turn(work('four'));
    await turns();
    expect(said.at(-1)).toBe('four begins');
  });

  it('goes on to the next when one fails', async () => {
    const turn = cardTurns(), failing = turn(() => Promise.reject(new Error('lost'))), next = turn(() => Promise.resolve('next'));
    await expectAsync(failing).toBeRejectedWithError('lost');
    expect(await next).toBe('next');
  });
});
