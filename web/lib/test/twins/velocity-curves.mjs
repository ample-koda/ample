import { velocityTable } from '../../midi-devices.mjs';

export default { table({ curve, at }) { const table = velocityTable(curve); return at.map((v) => table[v]); } };
