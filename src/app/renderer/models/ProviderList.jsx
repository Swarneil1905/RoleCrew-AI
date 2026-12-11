import React from 'react';
import { ProviderMark } from '../../design/ProviderMark.js';
import { Icon } from '../../design/Icon.js';
import { providerCatalog, providerStatus } from './models-model.mjs';

const statusIcon = { connected: 'done', rejected: 'failed', unreachable: 'failed', untested: 'idle', 'not-set-up': 'idle' };

export function ProviderList({ connections, tests, selected, onSelect }) {
  return <ul className="provider-list" aria-label="Providers">{providerCatalog.map(provider => {
    const connection = connections.find(item => item.connectionId === provider.id);
    const status = providerStatus(provider, connection, tests[provider.id] || null);
    return <li key={provider.id}>
      <button data-provider-row={provider.id} aria-current={selected === provider.id ? 'true' : undefined} onClick={() => onSelect(provider.id)}>
        <ProviderMark provider={provider.id} size={24} decorative />
        <span className="provider-name"><strong>{provider.name}</strong><span className="muted">{provider.about}</span></span>
        <span className={'provider-status status-' + status.id}><Icon name={statusIcon[status.id]} />{status.label}</span>
      </button>
    </li>;
  })}</ul>;
}
