---
name: browser-use
description: Instructions for the MyCodex cua_repl browser tool when inspecting or interacting with web pages in Edge or Chrome, including webpage accessibility checks.
---

# Browser automation

This skill describes `mcp__cua_repl__js`, which supports web pages in Edge and Chrome. Choose tools according to the user's task and available capabilities. Read its current tool instructions and returned documentation before further actions. Follow its first-call initialization rule; when selecting an already-running Edge browser, the entry point is `await cua.getBrowser({ id: "edge" })`. Use `chrome` for Google Chrome.

Continue with the documented tab-listing and page-inspection APIs. For accessibility work, inspect the requested page's semantic structure and keyboard behavior through the browser API.

The extension covers web page content in Edge and Chrome. Browser-internal pages and browser chrome may be inaccessible through the extension.

If `cua_repl` is absent, tell the user to open MyCodex's Options > Browser Control, enable browser control and select OK. MyCodex prepares the plugin and local bridge and applies the change when current work finishes. Extension installation is offered separately for Edge and Chrome on that page. If a browser or its extension cannot connect, report the actual browser-tool error. Preserve site approvals and all tool safety boundaries.
