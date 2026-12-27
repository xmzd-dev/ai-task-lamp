import assert from 'node:assert/strict';
import {appendFileSync, mkdtempSync, rmdirSync, unlinkSync, writeFileSync} from 'node:fs';
import {join} from 'node:path';
import {tmpdir} from 'node:os';
import {zstdCompressSync as compress} from 'node:zlib';
import {DshEvents} from './dsh-events.mjs';

const dir = mkdtempSync(join(tmpdir(), 'ai-task-lamp-'));
const file = join(dir, 'test.zstd');
const row = text => Buffer.from(JSON.stringify({type:text})+'\n');
const first = compress(row('one'));
const last = compress(row('two'));
try {
  for (let cut = 1; cut < last.length; ++cut) {
    writeFileSync(file, Buffer.concat([first, last.subarray(0,cut)]));
    const reader = new DshEvents(file);
    const read = n => Array.from(reader.readTo(n), x => x.type);
    assert.deepEqual(read(first.length+cut), ['one']);
    assert.equal(reader.offset, first.length);
    appendFileSync(file,last.subarray(cut));
    assert.deepEqual(read(first.length+last.length), ['two']);
    assert.deepEqual(read(first.length+last.length), []);
    writeFileSync(file,first);
    assert.deepEqual(read(first.length), ['one']);
  }
  const bytes = row('处理完成');
  const split = bytes.indexOf('处') + 1;
  const start = compress(bytes.subarray(0,split));
  const end = Buffer.concat([compress(bytes.subarray(split)), compress(Buffer.from('bad\n{}\n')), last]);
  writeFileSync(file,start);
  const log = new DshEvents(file);
  assert.deepEqual([...log.readTo(start.length)],[]);
  appendFileSync(file,end);
  assert.deepEqual([...log.readTo(start.length+end.length)], [{type:'处理完成'},{type:'two'}]);
  console.log('DSH partial frames, concatenation, UTF-8, truncation and duplicate checks passed');
} finally {
  unlinkSync(file);
  rmdirSync(dir);
}
