import { describe, expect, it } from 'vitest';
import { restoreKept } from './useTelemetry.ts';
import type { Snapshot } from './types.ts';

const snap = (over: Partial<Snapshot>): Snapshot => ({ session: null, player: null, events: [], ...over } as unknown as Snapshot);

describe('restoreKept', () => {
  it('puts back what the server left out because it had not changed', () => {
    const known = { session: null, events: [], setup: null, tyreSets: null };
    const session = { uid: '1' } as Snapshot['session'];
    const events = [{ t: 1, code: 'LGOT', text: 'Lights out' }];
    const setup = { frontWing: 3 } as never;
    restoreKept(snap({ session, events, player: { setup, tyreSets: null } as never }), undefined, known);

    const next = snap({ session: null, events: [], player: { setup: null, tyreSets: null } as never });
    restoreKept(next, ['session', 'events', 'player.setup'], known);

    expect(next.session).toBe(session);
    expect(next.events).toBe(events);
    expect(next.player!.setup).toBe(setup);
    expect(next.player!.tyreSets).toBeNull();
  });

  it('keeps a part across ticks without a player', () => {
    const known = { session: null, events: [], setup: null, tyreSets: null };
    const tyreSets = { fittedIdx: 0, sets: [] };
    restoreKept(snap({ player: { setup: null, tyreSets } as never }), undefined, known);
    restoreKept(snap({ player: null }), undefined, known);

    const back = snap({ player: { setup: null, tyreSets: null } as never });
    restoreKept(back, ['player.tyreSets'], known);
    expect(back.player!.tyreSets).toBe(tyreSets);
  });
});
