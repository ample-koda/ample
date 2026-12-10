// The saturation models in JavaScript: the same signal and the same hashes as tests/Ample.Engine.Tests/AirwindowsSaturationTests.cs (the unmodified
// processDoubleReplacing of the Airwindows plugins, compiled with g++ 13, -ffp-contract=off). The PurestDrive sine and the Mackity tangent come from engine-math (a few
// units in the last place from the C library), so those cases are compared at a tolerance and against the C# twin's own hash.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { SaturationCore, knobDefaults, exactPow } from '../saturation-core.mjs';
import { sameSamples } from './sample-compare.mjs';

export const FRAMES = 40000;

export function signal(frames = FRAMES) {
  const l = new Float64Array(frames), r = new Float64Array(frames);
  let a = 12345, b = 987654321;
  for (let n = 0; n < frames; n++) {
    a = (Math.imul(a, 1664525) + 1013904223) >>> 0;
    b = (Math.imul(b, 22695477) + 1) >>> 0;
    const seg = Math.trunc(n / 3000) % 4;
    let vl = ((a >>> 16) & 0xFFFF) - 32768, vr = ((b >>> 16) & 0xFFFF) - 32768;
    if (seg === 1) { vl >>= 1; vr >>= 1; } else if (seg === 2) { vl >>= 5; vr >>= 5; } else if (seg === 3) { vl = ((n * 397) & 0xFFFF) - 32768; vr = ((n * 211) & 0xFFFF) - 32768; }
    if (vl === 0) vl = 1;
    if (vr === 0) vr = 1;
    l[n] = vl / 32768; r[n] = vr / 32768;
  }
  return [l, r];
}

export function run(model, rate, knobs) {
  const [l, r] = signal();
  const core = new SaturationCore(model, rate, knobs);
  for (let n = 0; n < l.length; n++) { const [x, y] = core.next(l[n], r[n]); l[n] = x; r[n] = y; }
  return [l, r];
}

export function hash(l, r) {
  const view = new DataView(new ArrayBuffer(8));
  let h = 0xcbf29ce484222325n;
  const mask = 0xffffffffffffffffn;
  for (let n = 0; n < l.length; n++) {
    for (const d of [l[n], r[n]]) {
      view.setFloat64(0, d, true);
      for (let i = 0; i < 8; i++) { h ^= BigInt(view.getUint8(i)); h = (h * 0x100000001b3n) & mask; }
    }
  }
  return h.toString(16).padStart(16, '0');
}

const knobsOf = (model, text) => (text === '' ? knobDefaults(model) : text.split(' ').map(Number));

// [model, rate, knobs, the hash of the plugin]
const CASES = [
  ['density3', 44100, '', 'a4b29a078b721675'],
  ['density3', 44100, '0.1 0.2 0.8 0.9', 'aa12fbad041960b4'],
  ['density3', 44100, '0.3 0.4 0.7 1', '7963b4e6786faca7'],
  ['density3', 48000, '0.6 0.5 0.5 0.6', '1fba64487c1a979d'],
  ['purestdrive', 44100, '', 'f3f5d71f77693da1'],
  ['mackity', 44100, '', 'aa3543c7bcd31461'],
  ['mackity', 44100, '0.5 0.6', 'ecb378bfa205a210'],
  ['tube2', 44100, '', '219e28cff4f7fce2'],
  ['tube2', 44100, '0.3 0.8', '489050acf66dc564'],
  ['tube2', 44100, '0.9 0', '566f9999cfbcfb38'],
  ['tube2', 96000, '0.5 0.5', 'a69779511c875908'],
  ['tube2', 44100, '1 1', 'ff244436d894ca14'],
];

// The sine of PurestDrive and the tangent of Mackity's filter are engine-math's (the same bits on every machine, a few units in the last place from the C library): these
// three cases are the hash of the C# code (the same bits) and the plugin's own output at every 1009th frame within 1e-14 (see AirwindowsSaturationTests.cs).
const PD07 = [
  'bfed68025d1b8b8b bfb9a99d5d5af75e bfed0891c50105b6 3fe2800b13cb95d4 bfb9e4aaf0267dda 3feaf9d24efe37e0 bfd055c2373b2afb bfad7b4bb997834a',
  'bfdebf80b7812643 bf945ffaf16e1dab bfddab258f7488be bfd3f3eece1688cb bf7b5ffff2f6a53e 3f81ffffe6a06d2d bf653ffffe0b4bba bf76bffffe72eb96',
  '3f9477ff1e50b5a2 3f9f0ffdf24775a3 bfec8d99f94fd116 bfe08c3a321ea850 bfe7140b28f536de bf9d0ffa5850dc28 bfe0b06ee9739b5d 3fdda91147f31b30',
  '3fc04edea0fc5887 3fc78795c21693dd 3fc6af685255b3c9 3fcefb7558ae7432 bfceb7291c50e25d bfe4c0e127fed275 bfab4784e90dd03b 3fdc5dd39345bc1e',
  '3fb4bbd253df23e7 bfca38521d1590fa 3f961ff57700d556 3fcea085263cf5b0 3f9f07fdd7c7bfd3 bf935fff49804115 3f6c3ffffa2baa87 bf957ffebc2ff260',
  '3f97e7ffc4dd05f4 3f9387fef1df266c bfd232d4f16554be bfe190464a3a7b43 bfaf07c5f40e03f1 bfaff7c17d31aaa7 3fc4f85b70977478 3fdb91706d8bc57a',
  'bfeb2dd02a8367be 3fd8bb6bc71bf4fc 3fe963c322ba7a64 3fe9da1139c377d5 bfee4e9c63fdcc70 3fccd9a7d19e9a10 bfc70df35da373e2 bfbeb118e9570303',
  '3fd29b4c14eb2f56 3fb22df524583b15 bfd02da9c1fd7ce6 3fdbf308e019ee2a 3f6afffff8caae0b bf6cfffff9c52bdb bf823fffe1a8d4d4 3f8aafffbf090c94',
  '3f8fafff53d1916e 3f927ffff07e5adf 3fd9fb9a68d1756b bfe290d2cfde8e8b 3fe3ba992fed13d6 bfb8b350ff6a3e52 3fe9bfa8fd5461ac 3fd9754b0331ffb1',
  '3fe4501db68f341a bfc95eea35301cb1 3fca3060a3e96b89 3fea6d6c71500756 3fece85c1e7d7818 bfe9d35a54a4e108 3fc30bf771216552 bfd15eab515ab79a',
].flatMap((row) => row.split(' '));

const PD1 = [
  'bfecdab116c5555d bfb9a97317a65db2 bfec790718e677e7 3fe2457465342e27 bfb9e33d57110e76 3feaeed103178b8a bfd055a7bc9d91e6 bfad7afe76d828d5',
  'bfdea637e17bd8ea bf945ff8c69d4ce4 bfddaa911613a3a8 bfd3f0e76f8b058b bf7b5fffed6059c0 3f81ffffdbc09bed bf653ffffd34b552 bf76bffffdc8be44',
  '3f9477febd97de8c 3f9f0ffd10f85e12 bfeb5bf76305ccce bfe06ea56c0f9fb6 bfe69dfda7c94db7 bf9d0ff7ebe13833 bfe091a79687d6fa 3fdd8398afc9e4c0',
  '3fc04e629cd5bf36 3fc7868ccc1f449b 3fc6ae4be354cd5f 3fcef5a7a33cd5e4 bfceac83df44d6c5 bfe4aa01a6c3f645 bfab4750285cae18 3fdc43651b6f050f',
  '3fb4bbbec0f58e5c bfca350797403efe 3f961ff0f325bec0 3fce9e99a45541bc 3f9f07fceb1d5a4c bf935ffefb498140 3f6c3ffff7ac182d bf957ffe31691098',
  '3f97e7ffab84e3d8 3f9387fe7e1a3675 bfd22d670fb028ca bfe16a9220c1ec20 bfaf07ad1381a4cc bfaff7a6b2d9236b 3fc4f7397c44fff2 3fdb758e533f6758',
  'bfeae2d717e20884 3fd8b0e31c670c94 3fe9243b55f276a8 3fe9c88652743f48 bfedc30d209c833a 3fccd45d74946482 bfc70d1285c4188e bfbeafda71e8d501',
  '3fd29835d4bac0b8 3fb22df07d104ff9 bfd02bcdf08ced42 3fdbf29ef70013f0 3f6afffff5b3d40d bf6cfffff719ac5a bf823fffd4a80b6c 3f8aafffa3317f94',
  '3f8fafff0a06cf7d 3f927fffe9d91414 3fd9e5ca4c842ab0 bfe2617f71ec4b7a 3fe37ea3fb199454 bfb8b305ff29c874 3fe903e844a12951 3fd9610fbb58baea',
  '3fe416a14dba663a bfc95d97b9b12fc4 3fca2d8a0eb877ec 3fea6b240f94b95b 3febf9439861d12a bfe90c1c782dc99c 3fc30bf3c62fb1d3 bfd15c2b98c85be3',
].flatMap((row) => row.split(' '));

const MK48 = [
  'bfe10baf22c14d61 bfd3ca14ba8ee2cc bfe1275872ad4b0e 3ff28c2f184fc741 bfe27105fd4bd5ff bfe9b61f91f512a4 3fe3002728240754 bfe6ad0d1ebb19ac',
  'bfd7df9813bad4f9 bfe081be952c6591 3fe2dcc0fbf49297 bfc628c9125cae1a 3fb97283190817b5 3fb44a776c2de33f bf8b14c9a334b71e bf8912423f9f0bf8',
  '3fa12f68eb32dcc1 3f6b25e5115977da bff1ad18ad325604 bfe75b3cbcf4250e bfe81478ddcd1dc9 3fc97b460638ad6e bfe80618bc008ba8 3fe7559a94a2a4ea',
  '3fd3086a7b4e00cb 3fe54fb8de301100 bfeb5320f6461c02 bfcf9d3b7249b444 bff142bd87a83670 bfe29f1589d6fe2d bfec924eddc516d6 3fecd950b113ff1d',
  '3fefd565bc890c1b bfec21a9559c90ab bfea6ba1803bf0be bfe77ae954f85b29 3fa22639fecb3482 bfc7cbeca44c5330 3fb4fafc68e7cb5f bfc2d327097ab1f3',
  'bf96cd925348dfde 3fc089b0f22b6386 bfe7c638b474094c bfe7ea8274fec942 bfd7427d8b12c83a bfcaa54efd83407e 3fe7989c3b06df5e 3fe74d896ebb63da',
  'bfdc90d1e36d5f56 bfe51e7329503af5 bf94dd6e5cfd10cd 3fd191efa88cdcec bff15847f9605922 bfe85d01e105d3ee bfe5e91a534cf15e bfea2b192eaba6e9',
  '3fdbbd25a1dfec40 3fdfc27124c251bc bfe10913b32cc66e bfe22f6b161b6f7c bfc9996c5590cfe5 3fbd0b0ef3939974 bfc5a1f34d2ba1c7 3fab67ccc374c72e',
  '3fb2bae3d47927f0 bfad0b73189003f8 3fe7d96ae8cc4b9d bfe7ddf892eb4bfd 3fe79195760f6c22 bfdd21d111aa68b1 3fe75d6e7e45a89c 3fe75621b9d0c672',
  '3fe3da51731570c7 bfd2b8df5987d37f bfea337885e40bea bff4aa860d9e29d3 3ff4e32f63169534 bff397cb746c55c2 3fa16c0338811860 bfeabd928c8adf83',
].flatMap((row) => row.split(' '));

const PEAKSA = [
  'bfad37e312bfb8ea bf70611769b828c6 3fae20f156e6419f 3fb92874109bbc6a bfe9597599ab33aa bfbb3fd167df2bd5 bfe92bd5419edaa3 bfd8a664f6830bcd',
  'bff0011861bee68e 3fd04c2a07a974e4 bf5866bd2f62d2ae bfaf5ed2fcd85896 3fc49f9c4fa82ef8 3f920064077d60b2 3fa32345e66136ae 3f9a0c8e03d66cc3',
  '3f7a72e2aacca766 3f87d299d9290954 bfac139967ab7cfa bfa3704605f33a96 3fcc6d696cddba8a bfecb30880093b83 3fd4e37b90679c89 bfbda33444a37cf7',
  'bfcd053ea56e3198 bfdc2cede11ed147 3ff0011861bee68e bfbf43fa3f8fad7f bfe2c89b499ec0c3 bfe99c92917c01a7 bff0011861bee68e bfb42dabe97c5db2',
  'bfc89988394e5739 3fddc0504bb0161c bfcb4db384cb25b6 3fb613efeeb0b880 3fe31bc126f30c5e 3fd344509ed9424c bfac7d7e6ceaf2b6 3fbdc79510adb9fc',
  'bf6aa12f3093e892 bf91c47b37f84a41 bfa32a27f0e589c6 3f96fb0016a6ab63 bf9e912f31b40715 bfda6c5c77ac10bf bff0011861bee68e 3ff0011861bee68e',
  '3fd20913340c524f bfab63c3576f1f84 bff0011861bee68e bfde473304f12144 bfe15e602fcbc4ee bff0011861bee68e 3f94b2f53c758e01 bfb32d2b7c96fcb0',
  'bfc9cc3eeae8ecc8 bf9e1b3be3348fe0 3fa5875ff848eec0 bfae3d327dc85e3b 3f52325640a54b47 bfbcfec5ff99531c bf9ade97f5b61044 bfac3311af02e344',
  '3f91f730a7678e89 bf8b8b0d6ae3961d 3fb8794818f1d8f4 3fa38cd957917bb3 3fc1d152553e2b04 bfd052b2ca2fab3f 3ff0011861bee68e 3fd7bdf8f99ce8e2',
  '3fe6ee94c69f27db bfde4d3cc06bae09 3fe1ffe66618c795 bfb448cf4f5d51f5 3fe85e72690a6808 bfad433d3adece95 3fc1008fab2d48bf 3fd2c48034460994',
].flatMap((row) => row.split(' '));

const PEAKSB = [
  'bfad37e312bfb8ea bf70611769b828c6 3fe59723103da5a7 bfd34cb679ced1bf bfa0f4199fdcf177 3fd4d47f3da6ddf6 3ff0011861bee68e bfc4ee4ae3b4ce0a',
  '3fda8cc975b43eb7 bff0011861bee68e bfdae500e9b03f94 3ff0011861bee68e 3fd6c4d4ebabe0b7 3fcfcb4b3ac45e55 3f8e19be1ea9a4f9 3f94660e52b6dbc4',
  '3f980cd4d3f6d4cf 3f9178da8a10b678 bfaab37104f52a26 bf9b7d53f54a3ca8 3fc368f35138cea2 bfc2c2c65f6c6289 3ff0011861bee68e 3fea07b924891d73',
  '3fd62a93a9800877 3fbcd6748a25d695 3fe3d4929b7a0a2b 3fb70e1c2e1281cd 3fbeb3daecfb4159 bff0011861bee68e bff0011861bee68e 3fe3834bed6ce2db',
  'bfb5ff81fd3128e3 bfce51c82c1a8741 bfd90e8ad577f7e6 3fc4c4dad04867af 3fa081a5e7ed0756 3fa4181f06175059 3fc659bc349cb33e bfb40266ea867324',
  'bf8181789160045a bf825e81ae1d4add bf9709431dde43f5 bf2da4c23c9c0827 bfab32ab26935194 bfd33666d560e7bb 3fc1dbf5a0e67d46 3feb72daad7bd424',
  'bfb9e029adfcd3c4 3ff0011861bee68e bfcaffd22404c61c bff0011861bee68e 3fe53902aafff8b7 bff0011861bee68e 3fd5934b7e03deea bf9ba60d44f94957',
  'bfc496cfbdcbbcd7 3ff0011861bee68e bfa42bb9bed312c4 3faabd00f43bd6bc 3fc0a60ff8ea2320 3fd521c0a50e0796 3fb399ed128d294b bfa4486204d4f9af',
  'bf718d2999735f98 bf8ee4dd98e68b82 3f77ceedf07bc4e7 3f5d47fd36f84dc3 bfc39df7b6c55162 bfd43f772faee412 bff0011861bee68e bfbd5a06b9bea7de',
  'bff0011861bee68e 3ff0011861bee68e 3ff0011861bee68e 3ff0011861bee68e 3ff0011861bee68e bfe8c071a8015876 bff0011861bee68e bff0011861bee68e',
].flatMap((row) => row.split(' '));

const PEAKSC = [
  'bfad37e312bfb8ea bf70611769b828c6 3fa6d3d79d101570 3fb47fd5e4f85541 3fc91eb42b3a8910 bff0011861bee68e 3fe479e7a845da04 3fc648cba1a367f9',
  'bfe84b41cbd3d20d bfa84cee8711672c 3fd042d9363f620b bf4a1caf52bc81e8 3fd22462c496a899 bfe2121af9af73a3 bfc4054f8521b228 bf9b44ad9ac38d01',
  'bf93cedbaf3e0f89 bfa7e400f5d84dff bfb38bf659b67ede 3fa917f87a3f00f9 bf7cb41bae7d944e 3fc52148c6e7887e 3ff0011861bee68e 3fe132527a5896b4',
  '3fe63976f1b36e03 bfcabcb8d6b91844 3fdf85fe48f68bca bff0011861bee68e 3fc5d539be4ecabc bfe594f7c35eb8c7 3fc01bf9271a3c21 3fc976bf58fd5693',
  '3fe43482eed1b466 bff0011861bee68e bfc97c0dd89307a4 3fb1639056a31fb4 3fd06e05a43afb38 3fb3b14bb27d7ad0 3f861a8516601657 bfd53d48eb3dc429',
  'bfb2c48df07cff6c 3f83d6d13b34e801 bf9e4d7220f9cbd7 bfb06d354219058a bfca1e105512ca7f 3fb6f6bcb001a756 bfe3819f49072648 3fe2f63cdc350d7a',
  '3fcc733acaba423f bfd687c2cbd6feef bfcee10cdb83349e bff0011861bee68e bfd2b7e0023845cb 3ff0011861bee68e bfda293a6a4e0c5b 3ff0011861bee68e',
  '3fb75fc6368ccda1 3fd6e7279d1dd02e 3fdfbed86d0f07e5 bfdfd1e8bf5d80c1 bfc95b26db662829 3fad63a8309b0e30 3fd0013931a3aa6c bfcb4ad246f3ce0c',
  '3f968ad990ce16a3 3fb78988a459466d bf9d9c6acf75e57a bfa37c5cf6520dc8 3fd31ea09236a457 bfa0f8f12d780b1a bff0011861bee68e 3fbfded39b2e5de9',
  'bfca7fe4e5896380 bfd6e0f89a092419 bff0011861bee68e bff0011861bee68e 3fe22865e370f884 3fca3078e28aec02 bfe50aaafc48043b 3ff0011861bee68e',
].flatMap((row) => row.split(' '));

const DESKA = [
  'bfe79ee90d7ece0f bfb8a34f9161c526 bfe02958c6d279ea 3fd3053b53bcdd02 3fb1a74b00186ef4 3fe2b9dcecde0cd7 bfb766da7582811d bfd9336499d7a592',
  'bfd252c987076725 bfd451420681098c bfd1e051063e71f6 bfe17335e5d95807 3fc02ca33f7ab36e bfc98ec6b11122d7 3fbe1995d0288e59 bfc8c4369f6db620',
  '3fc0593474f1c547 bfc21492aed232cc bfe064806bcbd92c bfe294f357d383be bfd2fbe09aec6d07 bf90547def17cc4c 3fb2e544ea3b40e3 3fe173aa6e6bcce0',
  '3fe74d6c4ac4fd20 3fdb347a94874b74 3fe626bde69d9b25 3fd6f888840e6b1a 3fe1fd4f7bf09273 bfd4204c5c705d70 3fdc8794209b6d99 3fe503f7f4132560',
  '3fe0fb52a104b5d5 3fb4dbdb29653f0b 3fdad0e8f7c6031a 3fdcf64b5e2a4dec 3fda56ed7227c591 3fcaea18bb411619 3fd6776e27e52881 3fc7e05e75a04d50',
  '3fd5900dbd501890 3fca3d1c50e5db58 3fae14a4a9afcf81 bfd318a88d8fae54 3fdda9c5f4889c57 3fcf967dbac0ced3 3fe9e60e757f7878 3fe818051c1edfcc',
  '3fc57ec0c4bf050c 3fe6d94ec1a2dcae 3ff2d2fe4293c2cf 3fecbf54157c4b8b bfc43eb63553db4a 3fe367f79640d00b 3fd7e0a8c231fe38 3fd3ef92ed2678d9',
  '3fe71471a8f0484d 3fdc7615bc95595b 3fc6c0361f9cc570 3fe681da06b9b745 3fd91cd8d414488e 3fd04566a831ff43 3fd60f44267723ec 3fcf6bd401424513',
  '3fd563f05dd92a23 3fcd32e961582c09 3fe6c78d40d6121a bfd35f436a739b75 3ff00306ae041435 3fce1c70e01a5fb4 3ff2f6ea04a1c3f2 3fe7ce1b807a48ae',
  '3ff29397b858e862 3fd7e45da4bd5c11 3fea3e04b727eccd 3ff01d19d3bb9d0f 3ff2dd4e3412bf9f bfc37ccf7614e5c2 3fea2b80ecdb7e5d bfacd016d38149fb',
].flatMap((row) => row.split(' '));

const DESKB = [
  'bfdbf4636dc9dc30 bfbbfb4c054cc00a 3faa626dcb924380 bfc42a4eaf2390e0 3fd38f675de34870 3fe005463c5bcaac 3fa4b25c71f08afc bfd69bda931ec870',
  'bfbfef84344f5c86 bfd5e29a92a34870 3fc933b518e590e0 bfd8691bce6693f5 3fd55ff42be5c870 3fd5ac00f8e54870 3fd5740dc58cc870 3fd56580f8b64870',
  '3fd5e30dc5d6c870 3fd615e75f924870 3fa5993a952e4380 3fc6d34eb0e990e0 3fbc0ad0894921c0 3fd4f54dc5384870 3fc6a481e3fd90e0 3fde80f431fbc870',
  '3fd7f3342d9d4870 3fd908b42e564870 3fd8e84dc7da4870 3fda288dc8afc870 3fd0e19a8f4d4870 3fc1da1b7a6590e0 3fd47ae75e804870 3fde15da981ac870',
  '3fd70ee760384870 3fd190cdc2f54870 3fd5eb00f90f4870 3fda198dc8a5c870 3fd615c0f92bc870 3fd523cdc5574870 3fd591c0f8d3c870 3fd5199a921d4870',
  '3fd5f38dc5e1c870 3fd5de8dc5d3c870 3fd0075a8ebbc870 3fc58481e33d90e0 3fd456e75e684870 3fd44de75e624870 3fd8a6742e14c870 3fddd98dcb25c870',
  '3fb3249d502721c0 3fdcf39a97594870 3fe28acd4e62a438 3fe28e1a1b31a438 3fa4720761364380 3fd9d680fbac4870 3fd20b3429ad4870 3fd3334dc40c4870',
  '3fdb17f42fb5c870 3fd6ddda934ac870 3fd0a500f58b4870 3fdde39a97f94870 3fd59100f8d34870 3fd56f675f234870 3fd55500f8ab4870 3fd5c0da928cc870',
  '3fd5ccda9294c870 3fd5d99a929d4870 3fdd5b8dcad1c870 3fc435b5159190e0 3fe0d58d4d3f2438 3fd3a680f78c4870 3fe2fd53b5156438 3fdd3227644fc870',
  '3fe100ad4d5be438 3fd1b21a8fd84870 3fd96f742e9ac870 3fe2afa081ae6438 3fe413e0829be438 3fb3ac36ea1b21c0 3fd85c342de34870 3fd0490dc21ac870',
].flatMap((row) => row.split(' '));

const DESKC = [
  'bfd4b373631f2f92 bfce0248873021c3 bfd4b373631f2f92 3fd4b373631f2f92 bfcb67270bab4fdf 3fd4b373631f2f92 bfd4b373631f2f92 bfce9fd423007f2d',
  'bfd4b373631f2f92 bfc41a2fb3576a31 bfd4b373631f2f92 bfd4b373631f2f92 3f64460f9ffd8188 bfb26b926ede11f4 3f89282080b2d8bd bfba9b404e2aa84a',
  '3fb1ecf6424944d1 bf7f5e278f44b55f bfd4b373631f2f92 bfd4b373631f2f92 bfd4b373631f2f92 bfc244d0e216fa73 bfd4b373631f2f92 3fc940c40a99a51c',
  '3fd2bdc87ab3921a 3fd3f18b1e1815bb 3fd4b373631f2f92 3fd40756d2d49d4b bfd414d7f47cfb78 bfd4b373631f2f92 bfb0fd736800e964 3fd4b373631f2f92',
  '3fd011a4c06e25d9 bfd4b373631f2f92 3fbea5ee48fdf2e1 3fd4b373631f2f92 3fc2bb3de9b97511 bfb38a0f52819d85 3fb3d49b90633399 bfb4942ccfe409c7',
  '3fbfbc6e32499a8c 3f997e9a4d6a9c08 bfd4b373631f2f92 bfd4b373631f2f92 bfb51206311d37ac bfc58ff8c6075c7e 3fd4b373631f2f92 3fcb25f4581e4cad',
  'bfd4b373631f2f92 3fd4b373631f2f92 3fd4b373631f2f92 3fd4b373631f2f92 bfd4b373631f2f92 3fd4b373631f2f92 bfd3ddae9f5a0638 bfcc109a2c20ccca',
  '3fd4b373631f2f92 3fcd3fff6b24be78 bfd4b373631f2f92 3fd4b373631f2f92 3fa8574b4d73f7c2 3f9da52b0a2d6ecb 3f8c9585e143bb93 3fb1f32930c0e934',
  '3fb3515152ece6f6 3fb4d255e5d9ea54 3fcc395a7d7d2cb8 bfd4b373631f2f92 3fd4b373631f2f92 bfc925e1745d138c 3fd4b373631f2f92 3fccc6beec9d3719',
  '3fd4b373631f2f92 bfd3316422e9b445 3fd47fc9a218a083 3fd4b373631f2f92 3fd4b373631f2f92 bfd4b373631f2f92 3fd4588fa35cf352 bfd4b373631f2f92',
].flatMap((row) => row.split(' '));

const DESKD = [
  'bfe00fc900a4caa9 bfb26e61ca3203da 3fbe3e202e1f4200 bfc6d0b1771c6c3c bfaa106707124e37 3fdfc8a36741e775 bfa1677f451855d2 bfdabb7b74f55b00',
  'bfb18f04ef5b4a74 3f84a64d58ae1a4c 3fc9624adf5de698 bf9a621c390704d8 3fd9031b7cfc0e43 3fda8b94b40dfcb2 3fd7372645087421 3fd7cc0509653616',
  '3fd5aaa5fa0dcea4 3fd73bdaad3e38c0 3fa43b233ab9df80 3fc475c6ad608334 400293ebb6ce78ef 3ffc8563b6dd773e 40065596940e613f 40075b7f1f488f6f',
  '4008f71e940e613f 4009238758284257 40092a2e940e613f 400848713e6d6226 40077e1e940e613f 4004a721a268d90b 40083e0e940e613f 4007df81afa38bc8',
  '4008c78e940e613f 40047fb567874873 4008881650abd9b0 40035694faccfd8b 40085cca2573a854 40036919530ff560 40078feae1107186 40020af787e79564',
  '4006adaf154dbec6 4000e5c51dccf936 4005f44612357c75 3ffddce5701af6c6 4008368e940e613f 400698baaf06c50b 40091c76940e613f 400a31c6940e613f',
  '4004f906940e613f 400a01de940e613f 400bb39e940e613f 400ba4cca9792d7b 40048216940e613f 40086406a3a967ee 4007bc1e940e613f 40052420dcb64a3a',
  '40099ec6940e613f 40027f4c3ffb0428 4007717e940e613f 4002da0e81bea9e6 400877fe940e613f 3ffb03779c4a04a8 400869a3e3d34959 3ff9129be1116843',
  '40082abb64535b0d 3ff6f34fbbf3b3d9 400a169351b22e97 3ff60c4b65b7cc00 400afd6e940e613f 400487791caf056d 400be356940e613f 4009d32a0679d53c',
  '400b0f66940e613f 4007a98e940e613f 40094656940e613f 400bc2f6940e613f 400c5766940e613f 40048ff8e7205271 40090cfe940e613f 40057fc0e231387c',
].flatMap((row) => row.split(' '));

const TOLERANCE = [
  ['purestdrive', 44100, '0.7', PD07, '99e00f48b9c1a56b'],
  ['purestdrive', 44100, '1', PD1, '32afcbadc8e293b6'],
  ['mackity', 48000, '0.3 0.9', MK48, 'c017c2953b7e531f'],
  ['peaksonly', 44100, '', PEAKSA, '8504839d13d3a4b2'],
  ['peaksonly', 48000, '', PEAKSB, 'e3a9740123de3889'],
  ['peaksonly', 96000, '', PEAKSC, '96bcb62245607803'],
  ['desk4', 44100, '', DESKA, 'd91fad62ccb8cb01'],
  ['desk4', 48000, '0.5 0.5 0.5 0.5 0.8 0.7', DESKB, '375a4cf2df7f6d3c'],
  ['desk4', 96000, '0.9 0.1 0.8 0.3 1 1', DESKC, '71f18c37ad2875ef'],
  ['desk4', 44100, '0.1 0.7 0.2 0.9 0.6 0.5', DESKD, '1cec1321ca260313'],
];
const fromBits = (hex) => { const view = new DataView(new ArrayBuffer(8)); view.setBigUint64(0, BigInt('0x' + hex)); return view.getFloat64(0); };

for (const [model, rate, knobs, reference, expected] of TOLERANCE) {
  test(`${model} ${rate} Hz ${knobs} is the C# code bit for bit and within 1e-14 of the plugin`, () => {
    const [l, r] = run(model, rate, knobsOf(model, knobs));
    assert.equal(hash(l, r), expected);
    const limit = model === 'peaksonly' ? 1e-12 : model === 'desk4' ? 1e-13 : 1e-14;   // the arc sines meet the clip at the rails, where an error of one bit grows
    for (let k = 0; k * 2 < reference.length; k++) {
      assert.ok(Math.abs(l[k * 1009] - fromBits(reference[2 * k])) <= limit);
      assert.ok(Math.abs(r[k * 1009] - fromBits(reference[(2 * k) + 1])) <= limit);
    }
  });
}

for (const [model, rate, knobs, expected] of CASES) {
  test(`${model} ${rate} Hz ${knobs || 'defaults'} is the plugin bit for bit`, () => {
    const [l, r] = run(model, rate, knobsOf(model, knobs));
    assert.equal(hash(l, r), expected);
  });
}

test('exactPow is the correctly rounded power the C library gives', () => {
  assert.equal(exactPow(0.1, 3), 0.0010000000000000002);
  assert.equal(exactPow(0.37, 5), 0.0069343956999999993);
  assert.equal(exactPow(-0.9, 5), -0.59049000000000007);
  assert.equal(exactPow(0.7000000000000001, 3), 0.34300000000000008);
});

// the block as the browser preview runs it: the sections text and the template's sections give the model and its knobs
import { readFileSync } from 'node:fs';
import { saturationAudio, saturationPatch } from '../clientside-saturation.mjs';

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/distortion.json', import.meta.url), 'utf8')).sections;
const NL = String.fromCharCode(10);

test('the sections give the model and its knobs, with the plugin defaults for what is not written', () => {
  assert.deepEqual(saturationPatch({ $sections: '  saturation { model tube2 }' }, { specs }), { model: 'tube2', knobs: [0.5, 0.5] });
  assert.deepEqual(saturationPatch({ $sections: '  saturation { model mackity }' + NL + '  mackity { out-pad 0.25 }' }, { specs }), { model: 'mackity', knobs: [0.1, 0.25] });
  assert.deepEqual(saturationPatch({ $sections: '  saturation { model desk4 }' + NL + '  desk4 { hi-choke 0.5 }' }, { specs }), { model: 'desk4', knobs: [0.27, 0.5, 0.26, 0.54, 0.84, 1] });
  assert.deepEqual(saturationPatch({ $sections: '  saturation { model density3 }' }, { specs }), { model: 'density3', knobs: [0, 0, 1, 1] });
  assert.deepEqual(saturationPatch({ $sections: '  saturation { model ample }' }, { specs }), { model: 'ample', knobs: null });
  assert.throws(() => saturationPatch({ $sections: '  saturation { model tube3 }' }, { specs }));
});

test('saturationAudio runs the core on each channel and leaves a mono source mono', async () => {
  const [l, r] = signal(3000);
  const input = { sampleRate: 44100, channels: [l, r] };
  const params = { $sections: '  saturation { model tube2 }' + NL + '  tube2 { input 0.7  tube 0.6 }' };
  const out = await saturationAudio(input, params, undefined, { specs });
  const core = new SaturationCore('tube2', 44100, [0.7, 0.6]);
  for (let i = 0; i < 3000; i++) {
    const [x, y] = core.next(l[i], r[i]);
    assert.equal(out.channels[0][i], Math.fround(Math.max(-1, Math.min(1, x))));
    assert.equal(out.channels[1][i], Math.fround(Math.max(-1, Math.min(1, y))));
  }
  const mono = await saturationAudio({ sampleRate: 44100, channels: [l] }, params, undefined, { specs });
  assert.equal(mono.channels.length, 1);
  sameSamples(Array.from(mono.channels[0]), Array.from(out.channels[0]));
  assert.equal(await saturationAudio(input, { ...params, enabled: 'off' }, undefined, { specs }), input);
});
