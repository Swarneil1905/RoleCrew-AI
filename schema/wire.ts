import { Ajv2020 } from 'ajv/dist/2020.js';
import { fullFormats } from 'ajv-formats/dist/formats.js';
import contract from './protocol.schema.json' with { type: 'json' };
import { protocolVersion, resultSchemas, versionPattern } from '../src/app/protocol/generated/protocol.ts';
import type { EventsBatch, HelloResult, MethodResults, RunSummary, RunList, RunSummaryV11, RunListV11, RpcFailure, RpcRequest } from '../src/app/protocol/generated/protocol.ts';

const ajv = new Ajv2020({ formats: { 'date-time': fullFormats['date-time'] }, ownProperties: true });
ajv.addKeyword({ keyword: 'x-result', schemaType: 'object', valid: true });
ajv.addSchema(contract);
const semver = new RegExp(versionPattern);

function matches(ref: string, value: unknown): boolean {
  const validator = ajv.getSchema(contract.$id + ref);
  if (!validator) throw new Error('Missing protocol schema: ' + ref);
  return validator(value) === true;
}

export function requireCompatible(version: string): void {
  if (typeof version !== 'string' || !semver.test(version) || version.split('.')[0] !== protocolVersion.split('.')[0])
    throw new Error('Invalid or incompatible protocol version.');
}

export function parseRequest(value: unknown): RpcRequest {
  if (!matches('#/$defs/RpcRequest', value)) throw new Error('Invalid RPC request.');
  const request = value as RpcRequest;
  if (request.method === 'system.hello') requireCompatible(request.params.clientVersion);
  return request;
}

export function parseBatch(value: unknown): EventsBatch {
  if (!matches('#/$defs/EventsBatch', value)) throw new Error('Invalid events.batch notification.');
  const batch = value as EventsBatch;
  const { events, runId } = batch.params;
  for (const [i, event] of events.entries()) {
    if (event.runId !== runId || (i > 0 && event.seq !== events[i - 1]!.seq + 1))
      throw new Error('Event batch must contain contiguous events from one run.');
  }
  return batch;
}

type Response<T> = { ok: true; result: T } | { ok: false; error: RpcFailure['error'] };
type PeerResult<T> = T extends RunSummary ? T | RunSummaryV11 : T extends RunList ? T | RunListV11 : T;
type RequestKey<M> = { method: M; id: string };

export function parseResponse<M extends RpcRequest['method']>(request: RequestKey<M>, value: unknown): Response<MethodResults[M]>;
export function parseResponse<M extends RpcRequest['method']>(
  request: RequestKey<M>, value: unknown, peerVersion: string
): Response<PeerResult<MethodResults[M]>>;
export function parseResponse<M extends RpcRequest['method']>(
  request: RequestKey<M>, value: unknown, peerVersion: string = protocolVersion
): Response<MethodResults[M] | RunSummaryV11 | RunListV11> {
  requireCompatible(peerVersion);
  let shape: string = resultSchemas[request.method];
  if (['0', '1'].includes(peerVersion.split('.')[1]!)) {
    if (shape === '#/$defs/RunSummary' || shape === '#/$defs/RunList') shape += 'V11';
  }
  if (typeof value !== 'object' || value === null || !('id' in value) || value.id !== request.id)
    throw new Error('Mismatched response ID.');
  if ('error' in value) {
    if (!matches('#/$defs/RpcFailure', value)) throw new Error('Invalid RPC error.');
    return { ok: false, error: (value as RpcFailure).error };
  }
  if (!matches('#/$defs/RpcSuccess', value) || !('result' in value) || !matches(shape, value.result))
    throw new Error('Invalid result for RPC method.');
  if (request.method === 'system.hello') requireCompatible((value.result as HelloResult).protocolVersion);
  return { ok: true, result: value.result as MethodResults[M] | RunSummaryV11 | RunListV11 };
}
