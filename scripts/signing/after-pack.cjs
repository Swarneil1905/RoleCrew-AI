const { execFileSync } = require('node:child_process');
const path = require('node:path');
module.exports = async ({ appOutDir }) => {
  execFileSync('pwsh.exe', ['-NoProfile', '-NonInteractive', '-File',
    path.join(__dirname, 'sign-payload.ps1'), '-ApplicationDirectory', appOutDir],
    { stdio: 'inherit', windowsHide: true });
};

