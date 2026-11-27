'use strict';
const { spawn } = require('node:child_process');
process.stdin.once('data', () => {
  const child = spawn(process.execPath, ['-e', 'setInterval(() => {}, 60000)'], { stdio: 'ignore', windowsHide: true });
  process.stdout.write(String(child.pid) + '\n');
});
process.stdin.resume();

