import type { OutlinePoint } from '../../api/types.ts';
import type { Lap } from '../../laps/lapMath.ts';
import { OUTLINE_BINS } from '../../laps/lapView.ts';
import { apexOf, hasLine, insideOffset, linePoints, positionAt } from '../../laps/line.ts';
import { C, type Range } from '../../lib/chart.ts';
import type { Compared } from './CompareChart.tsx';

/** Zoomed below this share of the lap, the view is about a few corners, where comparing lines means something. */
const ZOOMED_SHARE = 0.6;
/** About an F1 track's width, to draw the learned track as a band. */
const TRACK_WIDTH_M = 12;

interface Props {
  headingId: string;
  laps: Compared[];
  refLap: Lap | null;
  /** The charts' shown range; the map follows it. */
  range: Range;
  len: number;
  /** The track outline learned from car positions. */
  outline: (OutlinePoint | null)[];
}

const fmtM = (m: number) => (Math.abs(m) < 0.05 ? 'on the reference line' : `${Math.abs(m).toFixed(1)} m ${m > 0 ? 'inside' : 'outside'}`);

/**
 * The compared laps' lines seen from above, over the stretch the charts show. Zoomed
 * into a corner it says how far inside or outside the reference each lap was at the
 * apex and where they were furthest apart.
 */
export function LineCompare({ headingId, laps, refLap, range, len, outline }: Props) {
  const head = (
    <div className="section-head">
      <h2 id={headingId}>Racing line</h2>
      <span className="aside">from above, over the stretch the charts show · zoom into a corner to compare</span>
    </div>
  );
  const shown = laps.filter((c) => hasLine(c.lap));
  if (!shown.length) {
    return <>{head}<p className="section-note">{laps.length
      ? 'These laps were recorded before world positions were kept; newer laps show their line here.'
      : 'Pick laps to compare their lines.'}</p></>;
  }

  const lines = shown.map((c) => ({ ...c, pts: linePoints(c.lap, range.from, range.to) }));
  const track = outline
    .map((p, i) => (p && ((i + 0.5) / OUTLINE_BINS) * len >= range.from && ((i + 0.5) / OUTLINE_BINS) * len <= range.to ? p : null))
    .filter((p): p is OutlinePoint => p !== null);
  const all = [...lines.flatMap((l) => l.pts), ...track];
  if (!all.length) return <>{head}<p className="section-note">No positions in this stretch.</p></>;

  const xs = all.map((p) => p.x), zs = all.map((p) => p.z);
  const minX = Math.min(...xs), maxX = Math.max(...xs), minZ = Math.min(...zs), maxZ = Math.max(...zs);
  const pad = Math.max(Math.max(maxX - minX, maxZ - minZ) * 0.08, TRACK_WIDTH_M);
  const viewBox = `${minX - pad} ${minZ - pad} ${maxX - minX + pad * 2} ${maxZ - minZ + pad * 2}`;
  const poly = (pts: { x: number; z: number }[]) => pts.map((p) => `${p.x.toFixed(2)},${p.z.toFixed(2)}`).join(' ');

  const corner = range.to - range.from <= len * ZOOMED_SHARE;
  const ref = refLap && hasLine(refLap) ? refLap : null;
  const apex = corner && ref ? apexOf(ref, range.from, range.to) : null;
  const apexAt = apex && ref ? positionAt(ref, apex.d) : null;
  const start = lines.find((l) => l.lap.id === ref?.id)?.pts[0] ?? lines[0].pts[0];

  const stats = corner && ref && apex ? lines.filter((l) => l.lap.id !== ref.id).map((l) => {
    const atApex = insideOffset(l.lap, ref, apex.d);
    let widest: { d: number; m: number } | null = null;
    for (let d = range.from; d <= range.to; d += 5) {
      const m = insideOffset(l.lap, ref, d);
      if (m !== null && (!widest || Math.abs(m) > Math.abs(widest.m))) widest = { d, m };
    }
    return { ...l, atApex, widest };
  }) : [];

  return (
    <>
      {head}
      <div className="line-wrap">
        <svg viewBox={viewBox} preserveAspectRatio="xMidYMid meet" role="img"
          aria-label={`Racing lines from ${Math.round(range.from)} m to ${Math.round(range.to)} m`}>
          {track.length > 1 && (
            <polyline points={poly(track)} fill="none" stroke="rgba(154, 164, 176, 0.14)" strokeWidth={TRACK_WIDTH_M} strokeLinecap="round" strokeLinejoin="round" />
          )}
          {lines.map((l) => (
            <polyline key={l.lap.id} points={poly(l.pts)} fill="none" stroke={l.colour} strokeWidth={l.lap.id === ref?.id ? 1.5 : 2}
              strokeDasharray={l.lap.id === ref?.id ? '6 4' : undefined} vectorEffect="non-scaling-stroke" strokeLinejoin="round">
              <title>{l.label}</title>
            </polyline>
          ))}
          {start && <circle cx={start.x} cy={start.z} r={pad * 0.18} fill={C.axis}><title>Start of the stretch</title></circle>}
          {apexAt && (
            <circle cx={apexAt.x} cy={apexAt.z} r={pad * 0.3} fill="none" stroke={C.cursor} strokeWidth={1.5} vectorEffect="non-scaling-stroke">
              <title>Apex: the reference lap's slowest point</title>
            </circle>
          )}
        </svg>
        {corner ? (
          stats.length > 0 && (
            <ul className="line-stats">
              {stats.map((s) => (
                <li key={s.lap.id}>
                  <i className="sw" style={{ background: s.colour }} aria-hidden />
                  <b>{s.label}</b>
                  <span>apex {s.atApex === null ? '—' : fmtM(s.atApex)}</span>
                  {s.widest && <span className="dim">furthest {fmtM(s.widest.m)} at {Math.round(s.widest.d)} m</span>}
                </li>
              ))}
            </ul>
          )
        ) : (
          <p className="section-note">Pick a loss zone or drag across the chart to zoom into a corner and compare the lines through it.</p>
        )}
      </div>
    </>
  );
}
