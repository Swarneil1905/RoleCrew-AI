# Recorded provider response provenance

These `*-recorded.stream` fixtures are sanitized extracts of actual HTTP response recordings. They complement the separately documented synthetic `<provider>.stream` fixtures. Public repository content was retrieved on 2026-11-27 without cloud credentials.

| Fixture | Immutable source | Captured values |
| --- | --- | --- |
| `openai-recorded.stream` | [pydantic/pydantic-ai: tests/models/cassettes/test_openai_stream/test_complete_stream_is_accepted_when_finish_reason_is_required.yaml](https://github.com/pydantic/pydantic-ai/blob/053be00ab982724a36e6454dd2e46d2944cdcfaf/tests/models/cassettes/test_openai_stream/test_complete_stream_is_accepted_when_finish_reason_is_required.yaml) | gpt-5-2025-08-07; 13 input / 11 output |
| `openrouter-recorded.stream` | [pydantic/pydantic-ai: tests/models/cassettes/test_openrouter/test_openrouter_stream_with_native_options.yaml](https://github.com/pydantic/pydantic-ai/blob/053be00ab982724a36e6454dd2e46d2944cdcfaf/tests/models/cassettes/test_openrouter/test_openrouter_stream_with_native_options.yaml) | x-ai/grok-4; 687 input / 187 output; reported cost 0.00333825 |
| `anthropic-recorded.stream` | [pydantic/pydantic-ai: tests/models/cassettes/test_anthropic/test_anthropic_model_thinking_part_stream.yaml](https://github.com/pydantic/pydantic-ai/blob/053be00ab982724a36e6454dd2e46d2944cdcfaf/tests/models/cassettes/test_anthropic/test_anthropic_model_thinking_part_stream.yaml) | claude-sonnet-5-5; 16 input / 1257 output |
| `gemini-recorded.stream` | [pydantic/pydantic-ai: tests/models/cassettes/test_openai_stream/test_gemini_stream_usage_replaces_running_totals.yaml](https://github.com/pydantic/pydantic-ai/blob/053be00ab982724a36e6454dd2e46d2944cdcfaf/tests/models/cassettes/test_openai_stream/test_gemini_stream_usage_replaces_running_totals.yaml) | gemini-3.1-flash-lite; 14 input / 110 output |
| `deepseek-recorded.stream` | [pydantic/pydantic-ai: tests/models/cassettes/test_deepseek/test_deepseek_model_thinking_stream.yaml](https://github.com/pydantic/pydantic-ai/blob/053be00ab982724a36e6454dd2e46d2944cdcfaf/tests/models/cassettes/test_deepseek/test_deepseek_model_thinking_stream.yaml) | deepseek-v4-flash; 90 input / 303 output |
| `kimi-recorded.stream` | [crmne/ruby_llm: spec/fixtures/vcr_cassettes/chat_streaming_responses_moonshot_kimi-k3_supports_streaming_responses.yml](https://github.com/crmne/ruby_llm/blob/575e2c0850c1f3bc30472650694feb3b7dfa7b95/spec/fixtures/vcr_cassettes/chat_streaming_responses_moonshot_kimi-k3_supports_streaming_responses.yml) | kimi-k3; 92 input / 79 output |
| `ollama-recorded.stream` | Captured locally on 2026-11-27 from the owner's already running Ollama service, POST `/api/chat`, by the parent task. No cloud service or credentials used. | qwen2.5:1.5b; answer `Ready`; 37 input / 2 output |

## License and provenance

The five Pydantic AI sources are pinned to commit `053be00ab982724a36e6454dd2e46d2944cdcfaf`. They contain HTTP request/response pairs and use the project's VCR test infrastructure; [the streaming tests](https://github.com/pydantic/pydantic-ai/blob/053be00ab982724a36e6454dd2e46d2944cdcfaf/tests/models/test_openai_stream.py) annotate captured network cases with `pytest.mark.vcr`. The direct Gemini recording names `generativelanguage.googleapis.com/v1beta/openai/chat/completions`, not the native Google endpoint or another vendor's compatibility proxy. The other source requests target their respective OpenAI, OpenRouter, Anthropic and DeepSeek API hosts.

Pydantic AI is MIT licensed, copyright Pydantic Services Inc. 2024 to present. The complete upstream notice is retained in [LICENSE-pydantic-ai.txt](LICENSE-pydantic-ai.txt).

The direct Kimi source is pinned to RubyLLM commit `575e2c0850c1f3bc30472650694feb3b7dfa7b95`. Its cassette names `https://api.moonshot.ai/v1/chat/completions`, `text/event-stream`, VCR 6.4.1 and a recorded date of 2026-11-18. It is a direct Moonshot capture, not a Kimi model behind another gateway. RubyLLM is MIT licensed, copyright 2025 Carmine Paolino. The complete upstream notice is retained in [LICENSE-ruby-llm.txt](LICENSE-ruby-llm.txt).

## Extraction and sanitization

Only the first recorded response's literal YAML body block is extracted. Request bodies, prompts, credentials, cookies and all HTTP headers are excluded entirely. SSE comments, named-event lines, blank-frame separators, frame order, content chunks, terminal markers, finish reasons, model identifiers and usage fields remain in their recorded positions. JSON whitespace is normalized during sanitization; this is application-event replay, not preservation of TCP packet boundaries or original JSON formatting.

Message/request IDs, fingerprints, signatures and obfuscation strings become `[REDACTED]`; numeric creation timestamps become zero. Reasoning/thinking content strings become empty strings, while the event and field structure remains. OpenRouter reasoning-detail text/summary/data/signatures are likewise emptied. Public answer text is retained unchanged. No private data or raw upstream request headers are committed.

The replay checks compare SHA-256 hashes of concatenated answer text, computed from the upstream response before sanitization, and assert exact reported input/output usage, cost where present, model and a single completed terminal event. The local Ollama replay asserts its captured answer and usage directly. Particularly useful recorded behavior includes:

- Gemini emits progressive usage totals; the adapter must replace them, not sum them.
- OpenAI emits a moderation event with null usage after its usage-bearing chunk.
- OpenRouter includes processing comments and a final reported cost.
- Anthropic emits thinking/signature and text blocks with message-level usage updates.
- DeepSeek interleaves nullable reasoning/content fields and ends with usage on the final choice.
- Kimi carries usage both on a terminating choice and on a separate empty-choices chunk; only top-level totals enter this contract.

## Limits

These snapshots verify captured protocols, not current model availability or future API changes. Sanitized reasoning/signatures are intentionally not validated cryptographically or replayed back to a provider. This suite makes no cloud requests. Tool execution, images, safety/refusal behavior and model-specific parameter support remain outside its coverage. Host dispatch remains pending issue #22.
