import '../design/styles.css';
import React from 'react';
import { createRoot } from 'react-dom/client';
import { Workbench } from './Workbench.jsx';
import { Thread } from './Thread.jsx';

createRoot(document.getElementById('root')).render(<Workbench renderThread={props => <Thread {...props} />} />);
