# Reference implementation

The independently written local token ledger follows techniques studied in
[CC Switch](https://github.com/farion1231/cc-switch), commit
`1ee2fdc3a791f1e73476c631c7ab7ce8fac0638f`, particularly
`src-tauri/src/services/session_usage_codex.rs` and
`src-tauri/src/proxy/usage/calculator.rs` (MIT license).

The study covered exact request usage, repeated quota snapshots, ordered fork
history exclusion, cached input accounting, and durable database deduplication.
No proxy, credential switching, network interception or CC Switch executable is used.
The reference source is available in the upstream CC Switch repository.
Its MIT license appears below.

Prices are independently verified from the official OpenAI model pages linked
in `pricing.json`. Amounts are estimated Standard API token equivalents, not a
subscription invoice. Tool fees, unavailable historical logs and models without
verified public prices are not assigned invented charges.

## CC Switch MIT License

MIT License

Copyright (c) 2025 Jason Young

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.