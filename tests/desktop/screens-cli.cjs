// `npm run test:screens` captures every screen; `-- --compare` writes app | target images for the v0.2 targets;
// `-- --compare --set v0.3` runs the v0.3 pixel gate (RD-01).
const { spawnSync } = require('node:child_process');
const path = require('node:path');
const args = process.argv.slice(2);
const set = args.includes('--set') ? args[args.indexOf('--set') + 1] : 'v0.2';
if (args.includes('--set') && !['v0.2', 'v0.3'].includes(set)) throw new Error('--set takes v0.2 or v0.3');
if (args.includes('--set') && !args.includes('--compare')) throw new Error('--set needs --compare');
const file = !args.includes('--compare') ? 'screens.cjs' : set === 'v0.3' ? 'compare-v03.cjs' : 'compare.cjs';
process.exit(spawnSync(process.execPath, ['--test', path.join(__dirname, file)], { stdio: 'inherit' }).status ?? 1);
