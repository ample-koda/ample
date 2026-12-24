import { keepsDecimals } from '../../studio-math.js';

export default { fine: ({ type, name }) => keepsDecimals(type, name) };
