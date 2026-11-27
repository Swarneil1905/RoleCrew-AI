import React from 'react';
import { iconPaths } from './iconPaths.js';

// The SVG never receives focus; the containing control owns keyboard interaction.
export function Icon({ name, size = 16, label, className }) {
  const paths = iconPaths[name];
  if (!paths) throw new Error(`Unknown icon: ${name}`);
  if (size !== 16 && size !== 20) throw new Error('Icon size must be 16 or 20');
  if (label !== undefined && (typeof label !== 'string' || !label.trim())) {
    throw new Error('A meaningful icon needs a nonempty label');
  }

  return React.createElement('svg', {
    xmlns: 'http://www.w3.org/2000/svg',
    width: size,
    height: size,
    viewBox: '0 0 24 24',
    fill: 'none',
    stroke: 'currentColor',
    strokeWidth: 1.5,
    strokeLinecap: 'round',
    strokeLinejoin: 'round',
    focusable: 'false',
    role: label === undefined ? undefined : 'img',
    'aria-hidden': label === undefined ? 'true' : undefined,
    'aria-label': label,
    className,
  }, paths.map(([tag, attrs], index) => React.createElement(tag, { ...attrs, key: index })));
}
