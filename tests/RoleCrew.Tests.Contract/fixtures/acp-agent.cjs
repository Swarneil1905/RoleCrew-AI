// Synthetic ACP v1 peer; shapes verified against SDK 1.9.0 (see research provenance).
const readline = require('node:readline');
const send = x => process.stdout.write(JSON.stringify({ jsonrpc: '2.0', ...x }) + '\n');
let prompt, mode, hasCrewServer;
const update = update => send({ method: 'session/update', params: { sessionId: 's1', update } });
readline.createInterface({ input: process.stdin }).on('line', line => {
  const m = JSON.parse(line);
  if (m.method === 'initialize') {
    if (m.params.protocolVersion !== 1 || m.params.clientCapabilities.fs) process.exit(2);
    const captured = require('./acp-' + (process.argv[2] || 'gemini') + '-initialize.json');
    send({ id: m.id, result: captured.result });
  } else if (m.method === 'session/new') {
    if (require('node:path').resolve(m.params.cwd) !== process.cwd() || !crewServersOk(m.params.mcpServers)) process.exit(3);
    hasCrewServer = m.params.mcpServers.length === 1;
    send({ id: m.id, result: { sessionId: 's1' } });
  } else if (m.method === 'session/prompt') {
    prompt = m.id; mode = m.params.prompt[0].text;
    if ((mode === 'crew') !== hasCrewServer)
      return send({ id: prompt, error: { code: -32602, message: 'Unexpected crew MCP configuration' } });
    if (mode === 'error') return send({ id: prompt, error: { code: -32603, message: 'private secret' } });
    if (mode === 'malformed') return process.stdout.write('not-json\n');
    if (mode === 'exit') { update({sessionUpdate:'agent_message_chunk',content:{type:'text',text:'partial'}}); return process.exit(0); }
    if (mode === 'orphan') {
      const child = require('node:child_process').spawn(process.execPath,['-e','setInterval(()=>{},1000)'],{stdio:'ignore',windowsHide:true});
      update({sessionUpdate:'agent_message_chunk',content:{type:'text',text:String(child.pid)}});
      return process.exit(0);
    }
    if (mode === 'wrong-session') return send({method:'session/update',params:{sessionId:'other',update:{sessionUpdate:'agent_message_chunk',content:{type:'text',text:'wrong'}}}});
    if (mode === 'partial') {
      update({sessionUpdate:'tool_call',toolCallId:'tool-1',title:'Preparing',kind:'read',status:'pending'});
      update({sessionUpdate:'tool_call_update',toolCallId:'tool-1',title:'Write final report',kind:'edit',locations:[{path:'final.md'}],rawInput:{path:'final.md',amount:42}});
      update({sessionUpdate:'tool_call_update',toolCallId:'tool-1',title:null,kind:null,status:null,locations:null,rawInput:null});
    }
    send({ id: 'permission-1', method: 'session/request_permission', params: {
      sessionId: 's1', toolCall: mode === 'partial' || mode === 'minimal-permission'
        ? {toolCallId:'tool-1',locations:null}
        : { toolCallId: 'tool-1', title: 'Write report', kind: 'edit', locations: [{path:'report.md'}] },
      options: [{optionId:'persistent',kind:'allow_always',name:'Always'}, ...(mode === 'unsafe' ? [] : [{optionId:'one',kind:'allow_once',name:'Once'}])]
    }});
  } else if (m.id === 'permission-1') {
    if (m.result.outcome.outcome === 'selected') {
      if (m.result.outcome.optionId !== 'one') process.exit(4);
      if (mode === 'partial') {
        update({sessionUpdate:'tool_call_update',toolCallId:'tool-1',status:'in_progress'});
        update({sessionUpdate:'tool_call_update',toolCallId:'tool-1',rawOutput:{saved:true}});
        update({sessionUpdate:'tool_call_update',toolCallId:'tool-1',rawOutput:null,status:null});
        update({sessionUpdate:'tool_call_update',toolCallId:'tool-1',status:'completed'});
        return send({id:prompt,result:{stopReason:'end_turn'}});
      }
      update({sessionUpdate:'agent_message_chunk',content:{type:'text',text:'Hello '}});
      update({sessionUpdate:'agent_message_chunk',content:{type:'text',text:'world'}});
      update({sessionUpdate:'tool_call',toolCallId:'tool-1',title:'Write report',kind:'edit',status:'in_progress',rawInput:{path:'report.md'}});
      update({sessionUpdate:'tool_call_update',toolCallId:'tool-1',status:'completed',rawOutput:{saved:true}});
    }
    send({id:prompt,result:{stopReason:'end_turn'}});
  } else if (m.method === 'session/cancel') send({id:prompt,result:{stopReason:'cancelled'}});
});

// A crew session passes exactly one stdio MCP server; plain sessions pass none.
function crewServersOk(list) {
  if (list.length === 0) return true;
  const [s] = list;
  return list.length === 1 && s.name === 'rolecrew-crew' && s.command === 'rolecrew-core' &&
    s.args.length === 1 && s.args[0] === '--crew-mcp' && s.env.length === 2 &&
    s.env.some(e => e.name === 'ROLECREW_MCP_TOKEN' && e.value === 'token') &&
    s.env.some(e => e.name === 'ROLECREW_MCP_PIPE' && e.value === 'pipe');
}
