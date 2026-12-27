// DSH appends compressed JSON Lines. Let Node decode concatenated Zstandard
// streams, committing only the bytes the decoder has successfully read.
import {closeSync, openSync, readSync} from 'node:fs';
import {zstdDecompressSync} from 'node:zlib';

const signature = Buffer.from([0x28, 0xb5, 0x2f, 0xfd]);
const maxChunk = 32 * 1024 * 1024;
const maxPlain = 64 * 1024 * 1024;

function completePrefix(bytes) {
  // If a writer is still appending, try the beginning of the newest frame
  // as a possible endpoint. A marker alone never counts as a valid boundary.
  let end = bytes.length;
  // Node can accept up to three bytes of a subsequent header as padding.
  // Keep that suffix for the next read only if the preceding data is complete.
  for (let n = 1; n < signature.length && n < end; n++) {
    if (!bytes.subarray(-n).equals(signature.subarray(0,n))) continue;
    try {
      const data = zstdDecompressSync(bytes.subarray(0,-n), {maxOutputLength:maxPlain});
      return {data, end:end-n};
    } catch { /* A complete stream may coincidentally end in these bytes. */ }
  }
  while (end > 0) {
    try {
      const data = zstdDecompressSync(bytes.subarray(0, end), {maxOutputLength:maxPlain});
      return {data, end};
    } catch (err) {
      if (err.code !== 'Z_BUF_ERROR' && err.code !== 'ERR_BUFFER_TOO_LARGE') throw err;
      end = bytes.lastIndexOf(signature, end - 1);
    }
  }
  return null;
}

export class DshEvents {
  offset = 0;
  #tail = Buffer.alloc(0);
  #file;

  constructor(filename) { this.#file = filename; }

  *readTo(limit) {
    if (limit < this.offset) {
      this.offset = 0;
      this.#tail = Buffer.alloc(0);
    }
    if (limit === this.offset) return;
    const file = openSync(this.#file, 'r');
    try {
      let capacity = 512 * 1024;
      while (this.offset < limit) {
        const input = Buffer.allocUnsafe(Math.min(capacity, limit - this.offset));
        const size = readSync(file, input, 0, input.length, this.offset);
        if (!size) return;
        const batch = completePrefix(input.subarray(0, size));
        if (!batch) {
          if (this.offset + size >= limit) return; // retry on the next poll
          if (capacity >= maxChunk) throw new RangeError('DSH compressed event too large');
          capacity = Math.min(maxChunk, capacity * 2);
          continue;
        }

        this.offset += batch.end;
        const lines = this.#tail.length ? Buffer.concat([this.#tail, batch.data]) : batch.data;
        let start = 0;
        for (let nl; (nl = lines.indexOf(10, start)) !== -1; start = nl + 1) {
          let item;
          try { item = JSON.parse(lines.toString('utf8', start, nl)); }
          catch { continue; }
          if (typeof item?.type === 'string') yield item;
        }
        // Retain raw bytes so a UTF-8 codepoint may span multiple writes.
        this.#tail = Buffer.from(lines.subarray(start));
        if (this.#tail.length > maxPlain) throw new RangeError('DSH line too large');
      }
    } finally { closeSync(file); }
  }
}
