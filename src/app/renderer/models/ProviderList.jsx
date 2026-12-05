import React from 'react';
import { ProviderMark } from '../../design/ProviderMark.js';
import { Icon } from '../../design/Icon.js';
import { providerCatalog, providerStatus } from './models-model.mjs';

const statusIcon = { connected: 'done', rejected: 'failed', unreachable: 'failed', untested: 'idle', 'not-set-up': 'idle' };

export function ProviderList({ connections, tests, counts, selected, onSelect, onManage }) {
  return <table className="provider-table" aria-label="Providers">
    <thead><tr><th>Provider</th><th>Where it runs</th><th>Status</th><th>Models</th><th><span className="sr-only">Actions</span></th></tr></thead>
    <tbody>{providerCatalog.map(provider => {
      const connection = connections.find(item => item.connectionId === provider.id);
      const status = providerStatus(provider, connection, tests[provider.id] || null);
      const setUp = status.id !== 'not-set-up';
      return <tr key={provider.id} data-provider-row={provider.id} aria-selected={selected === provider.id}>
        <td><button className="provider-name" disabled={!setUp} aria-pressed={selected === provider.id} onClick={() => onSelect(provider.id)}>
          <ProviderMark provider={provider.id} size={24} decorative /><span>{provider.name}</span></button></td>
        <td>{provider.location === 'local' ? 'Local' : 'Cloud'}</td>
        <td><span className={'provider-status status-' + status.id}><Icon name={statusIcon[status.id]} />{status.label}</span></td>
        <td>{setUp ? counts[provider.id] ?? 0 : '—'}</td>
        <td><button onClick={() => onManage(provider.id)} aria-label={(setUp ? 'Manage ' : 'Set up ') + provider.name}>
          {setUp ? 'Manage' : 'Set up'}</button></td>
      </tr>;
    })}</tbody>
  </table>;
}
