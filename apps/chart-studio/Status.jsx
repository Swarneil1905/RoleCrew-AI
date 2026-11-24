// Adapted from Kibo UI's Status, StatusIndicator and StatusLabel (MIT, see NOTICE.txt).
// The workbench uses its own colors and a static indicator for immutable output.
export function Status({ source, children }) {
  return <span className={'source-status ' + source}><span className="status-indicator" aria-hidden="true"/><span>{children}</span></span>;
}
