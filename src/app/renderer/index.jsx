import '../design/styles.css';
import React, { useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';

function Workspace() {
  const [state, setState] = useState('Connecting to core…');
  useEffect(() => {
    let stopped = false;
    let timer;
    async function check() {
      let status;
      try {
        await window.rolecrew.request('system.ping', {});
        status = 'Core connected';
      } catch {
        status = 'Reconnecting to core…';
      }
      if (!stopped) {
        setState(status);
        timer = setTimeout(check, 2000);
      }
    }
    check();
    return () => { stopped = true; clearTimeout(timer); };
  }, []);
  return <main><h1>RoleCrew AI</h1><p role="status">{state}</p></main>;
}

createRoot(document.getElementById('root')).render(<Workspace />);
