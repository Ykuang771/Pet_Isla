// Decode concatenated DSH zstd frames. Only JSON records are emitted to stdout.
// Frame structure follows the Zstandard format and CC Switch session_usage_dsh.rs.
const fs = require('fs');
const zlib = require('zlib');
const data = fs.readFileSync(process.argv[2]);
let pos = 0;
while (pos < data.length) {
  const start = pos;
  if (pos + 5 > data.length) break;
  if (data.readUInt32LE(pos) !== 0xfd2fb528) throw Error('Invalid zstd frame');
  pos += 4;
  const d = data[pos++];
  if (d & 0x18) throw Error('Invalid zstd descriptor');
  const single = !!(d & 0x20), flag = d >> 6, dict = d & 3;
  pos += (single ? 0 : 1) + (dict === 3 ? 4 : dict) + (flag ? 1 << flag : single ? 1 : 0);
  if (pos > data.length) break;
  let complete = false;
  while (pos + 3 <= data.length) {
    const h = data.readUIntLE(pos, 3); pos += 3;
    const type = (h >> 1) & 3;
    if (type === 3) throw Error('Invalid zstd block');
    pos += type === 1 ? 1 : h >> 3;
    if (pos > data.length) break;
    if (h & 1) { complete = true; break; }
  }
  if (!complete) break;
  if (d & 4) pos += 4;
  if (pos > data.length) break;
  process.stdout.write(zlib.zstdDecompressSync(data.subarray(start, pos)));
}
