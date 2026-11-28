const path = require('node:path');

module.exports = {
  extends: path.resolve(__dirname, '../../src/app/electron-builder.yml'),
  forceCodeSigning: true,
  win: {
    signtoolOptions: {
      certificateSha1: process.env.ROLECREW_CERTIFICATE,
      signingHashAlgorithms: ['sha256'],
      rfc3161TimeStampServer: process.env.ROLECREW_TIMESTAMP,
    },
  },
  afterPack: require('./after-pack.cjs'),
};

