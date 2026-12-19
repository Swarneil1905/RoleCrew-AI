// How to put the app in the state each v0.3 target shows (RD-01).
// A screen issue adds its entry here, then sets "done": true for it in docs/design/mockups/v0.3/screens.json.
// From then on CI fails when the app drifts from that target.
//
// Entry shape: name: { fixture: 'fixture-name', open: async page => { ...clicks that reach the state... } }
const screens = {};

module.exports = { screens };
