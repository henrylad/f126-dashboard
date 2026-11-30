// A minimal ZIP writer with no dependency. Files are deflated with the browser's own
// CompressionStream when it has one (CSV shrinks to a fraction), or stored
// uncompressed otherwise. Every unzip tool and operating system opens both.

const CRC_TABLE = (() => {
  const t = new Uint32Array(256);
  for (let n = 0; n < 256; n++) {
    let c = n;
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
    t[n] = c >>> 0;
  }
  return t;
})();

export function crc32(bytes: Uint8Array): number {
  let c = 0xffffffff;
  for (let i = 0; i < bytes.length; i++) c = CRC_TABLE[(c ^ bytes[i]) & 0xff] ^ (c >>> 8);
  return (c ^ 0xffffffff) >>> 0;
}

/** MS-DOS date and time, as ZIP stores them. */
function dosTime(d: Date): { time: number; date: number } {
  return {
    time: (d.getHours() << 11) | (d.getMinutes() << 5) | (d.getSeconds() >> 1),
    date: ((d.getFullYear() - 1980) << 9) | ((d.getMonth() + 1) << 5) | d.getDate(),
  };
}

interface Entry { name: Uint8Array; data: Uint8Array; size: number; crc: number; deflated: boolean }

/** Builds a ZIP archive of text files (UTF-8), stored uncompressed. */
export function zip(files: { name: string; text: string }[], now = new Date()): Uint8Array<ArrayBuffer> {
  const enc = new TextEncoder();
  return write(files.map((f) => {
    const data = enc.encode(f.text);
    return { name: enc.encode(f.name), data, size: data.length, crc: crc32(data), deflated: false };
  }), now);
}

/** Like {@link zip}, but deflates each file when the runtime can (CompressionStream). */
export async function zipDeflated(files: { name: string; text: string }[], now = new Date()): Promise<Uint8Array<ArrayBuffer>> {
  if (typeof CompressionStream === 'undefined') return zip(files, now);
  const enc = new TextEncoder();
  const entries = await Promise.all(files.map(async (f): Promise<Entry> => {
    const raw = enc.encode(f.text);
    const packed = new Uint8Array(await new Response(new Blob([raw]).stream().pipeThrough(new CompressionStream('deflate-raw'))).arrayBuffer());
    // Tiny files can grow when deflated; store those.
    return packed.length < raw.length
      ? { name: enc.encode(f.name), data: packed, size: raw.length, crc: crc32(raw), deflated: true }
      : { name: enc.encode(f.name), data: raw, size: raw.length, crc: crc32(raw), deflated: false };
  }));
  return write(entries, now);
}

function write(entries: Entry[], now: Date): Uint8Array<ArrayBuffer> {
  const { time, date } = dosTime(now);
  const localSize = entries.reduce((n, e) => n + 30 + e.name.length + e.data.length, 0);
  const centralSize = entries.reduce((n, e) => n + 46 + e.name.length, 0);
  const out = new Uint8Array(new ArrayBuffer(localSize + centralSize + 22));
  const view = new DataView(out.buffer);
  let p = 0;
  const u16 = (v: number) => { view.setUint16(p, v, true); p += 2; };
  const u32 = (v: number) => { view.setUint32(p, v, true); p += 4; };
  const bytes = (b: Uint8Array) => { out.set(b, p); p += b.length; };
  // Method 8 = deflate, 0 = stored; version 2.0 is needed for deflate.
  const method = (e: Entry) => (e.deflated ? 8 : 0);

  const offsets: number[] = [];
  for (const e of entries) {
    offsets.push(p);
    u32(0x04034b50); u16(20); u16(0x0800); u16(method(e)); u16(time); u16(date);
    u32(e.crc); u32(e.data.length); u32(e.size); u16(e.name.length); u16(0);
    bytes(e.name);
    bytes(e.data);
  }
  const central = p;
  entries.forEach((e, i) => {
    u32(0x02014b50); u16(20); u16(20); u16(0x0800); u16(method(e)); u16(time); u16(date);
    u32(e.crc); u32(e.data.length); u32(e.size); u16(e.name.length); u16(0); u16(0);
    u16(0); u16(0); u32(0); u32(offsets[i]);
    bytes(e.name);
  });
  const centralLength = p - central;
  u32(0x06054b50); u16(0); u16(0); u16(entries.length); u16(entries.length);
  u32(centralLength); u32(central); u16(0);
  return out;
}
