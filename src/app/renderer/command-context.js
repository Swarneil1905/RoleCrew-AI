// Binds registry commands to the Workbench and to the element that had focus when the command was invoked.
export function commandContext(api, target) {
  const row = () => target?.isConnected ? target.closest('[data-index]') : null;
  return {
    ...api,
    target,
    exists: selector => !!document.querySelector(selector),
    existsIn: selector => !!row()?.querySelector(selector + ':not(:disabled)'),
    click(selector) {
      const control = document.querySelector(selector);
      control?.click();
      return !!control;
    },
    clickIn(selector) { row()?.querySelector(selector + ':not(:disabled)')?.click(); },
    // Views (thread, diff) own their keyboard behavior; this hands them the same command id.
    view: id => window.dispatchEvent(new CustomEvent('rolecrew:command', { detail: { id, target } }))
  };
}

export const available = (command, ctx) => !command.when || command.when(ctx);
