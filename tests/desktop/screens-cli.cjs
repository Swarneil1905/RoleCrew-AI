// `npm run test:screens` captures every screen; `npm run test:screens -- --compare` writes app | target images instead.
const { spawnSync } = require('node:child_process');
const path = require('node:path');
const file = process.argv.includes('--compare') ? 'compare.cjs' : 'screens.cjs';
process.exit(spawnSync(process.execPath, ['--test', path.join(__dirname, file)], { stdio: 'inherit' }).status ?? 1);
