import React from 'react';
import './theme-preview.css';

export function ThemePreview({ theme }) {
  return <span aria-hidden="true" className="rc-theme-preview" data-theme={theme === 'system' ? undefined : theme}>
    {theme === 'system' && <><span data-theme="dark" /><span data-theme="light" /></>}
    <i /><i /><i />
  </span>;
}
