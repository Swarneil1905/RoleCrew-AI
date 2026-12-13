import React, { useEffect, useState } from 'react';
import { workingText } from './thread-model.mjs';

// Ticks once a second so a slow local model reads as working, not stuck (QA-02).
export function WorkingLine({ working }) {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => { const timer = setInterval(() => setNow(Date.now()), 1000); return () => clearInterval(timer); }, [working]);
  return <p className="thread-working" role="status"><span className="thread-working-dot" aria-hidden="true" />{workingText(working, now)}</p>;
}
