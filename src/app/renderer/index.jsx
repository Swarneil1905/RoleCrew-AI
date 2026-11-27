import '../design/styles.css';
import React from 'react';
import { createRoot } from 'react-dom/client';

function Workspace() {
  return <main><h1>RoleCrew AI</h1></main>;
}

createRoot(document.getElementById('root')).render(<Workspace />);
