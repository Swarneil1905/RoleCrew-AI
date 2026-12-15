import { useEffect, useState } from 'react';

// The current time, refreshed every `every` milliseconds while `live` is true, so ages and durations keep moving (QA-07).
export function useNow(every, live = true) {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    if (!live) return undefined;
    setNow(Date.now());
    const timer = setInterval(() => setNow(Date.now()), every);
    return () => clearInterval(timer);
  }, [every, live]);
  return now;
}
