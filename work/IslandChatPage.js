// One synchronous call per host action in a dedicated WebView2. No installed
// handlers, cross-frame access, cookies, network requests or clipboard access.
(function (request) {
    "use strict";
    const result = state => ({state});
    const sites = {
        qwen: {
            hosts: ["www.qianwen.com", "qianwen.com"],
            editor: 'textarea.message-input-textarea',
            fallbackEditor: '[contenteditable="true"][role="textbox"],[data-lexical-editor="true"]',
            send: '#send-message-button',
            fallbackSend: '.send-btn,.send-button,[class^="sendButton-"],[class^="send-btn-"],[class^="send-button-"],[class^="sendBtn_"]',
            user: '.question-text-card,.bubble-uo23is,.user-message-content,[class^="questionText-"]',
            bot: '.tongyi-markdown,.answer-text-card,.qwen-markdown'
        },
        doubao: {
            hosts: ["www.doubao.com", "doubao.com"],
            editor: 'textarea[data-testid="chat_input_input"],[data-testid="chat_input_input"] textarea,[data-testid="chat_input_input"][contenteditable="true"],[data-testid="chat_input_input"] [contenteditable="true"],#input-engine-container [contenteditable="true"]',
            fallbackEditor: '.ProseMirror[contenteditable="true"]',
            send: '[data-testid="chat_input_send_button"],[data-testid="chat_input_send_button"] button,.send-btn-wrapper button,.send-btn-wrapper[role="button"],#input-engine-container .send-btn-wrapper,#input-engine-container [class*="send-btn-wrapper-"] button',
            user: '[data-testid="send_message"],.list_items > .v_list_row > :has(+ [class*="message-action-bar-"])',
            bot: '[data-testid="receive_message"],.list_items > .v_list_row > [class*="mergedSelectionScope-"]'
        },
        deepseek: {
            hosts: ["chat.deepseek.com"],
            editor: 'textarea#chat-input,textarea[placeholder*="DeepSeek" i]',
            send: '.ds-send-button,button.ds-it-btn-send',
            user: '.ds-message:not(:has(.ds-markdown,.ds-loading,.ds-think-content,[class*="think" i])):not([data-message-author-role="assistant"])',
            bot: '.ds-markdown'
        },
        gemini: {
            hosts: ["gemini.google.com"],
            editor: 'rich-textarea [contenteditable="true"],textarea[aria-label*="Gemini"]',
            fallbackEditor: '.ql-editor[contenteditable="true"]',
            send: 'button.send-button,button[data-test-id="send-button"]',
            user: 'user-query,user-query-content,.query-text',
            bot: 'model-response,.model-response,message-content'
        },
        copilot: {
            hosts: ["copilot.microsoft.com", "copilot.com"],
            editor: 'textarea#userInput,textarea[data-testid="composer-input"],#userInput[contenteditable="true"]',
            send: 'button[data-testid="submit-button"],button[data-testid="composer-submit-button"]',
            user: '[data-content="user"],.user-turn,[data-testid="user-message-content"]',
            bot: '[data-content="assistant"],.bot-turn,[data-testid="response-message"],[data-testid="ai-message"]'
        },
        claude: {
            hosts: ["claude.ai"],
            editor: '[data-testid="chat-input"][contenteditable="true"],[aria-label*="Claude"][contenteditable="true"]',
            fallbackEditor: '.ProseMirror[contenteditable="true"]',
            send: 'button[data-testid="send-message-button"]',
            user: '.font-user-message,[data-testid="user-message"]',
            bot: '.font-claude-response,[data-is-streaming]'
        },
        kimi: {
            hosts: ["www.kimi.com", "kimi.com"],
            editor: '.chat-input-editor[contenteditable="true"],#chat-box [contenteditable="true"]',
            send: '#chat-box .send-button-container,.send-button-container [name="Send"]',
            user: '.chat-content-item-user,.segment-user',
            bot: '.chat-content-item-assistant,.segment-assistant'
        },
        minimax: {
            hosts: ["agent.minimax.cn"],
            editor: '.chat-input [contenteditable="true"],textarea[placeholder*="MiniMax" i]',
            fallbackEditor: '.tiptap[contenteditable="true"]',
            send: 'button[data-testid="send-message"],.chat-input .send-button',
            user: '.message-user,[data-message-type="user"]',
            bot: '.message-assistant,[data-message-type="assistant"],.assistant-message-content'
        },
        yuanbao: {
            hosts: ["yuanbao.tencent.com"],
            editor: '.agent-chat__input [contenteditable="true"]',
            fallbackEditor: '.ql-editor[contenteditable="true"]',
            send: '.agent-chat__input__send,.agent-chat__input-box__send,.hy-chat-input-send-btn,.hyc-send-button,a[class*="style__send-btn"]:not([href])',
            user: '.agent-chat__bubble--human,.agent-chat__conv--human',
            bot: '.agent-chat__bubble--ai,.agent-chat__conv--ai'
        },
        wenxin: {
            hosts: ["wenxin.baidu.com", "yiyan.baidu.com"],
            editor: '#dialogue-input,[class*="dialogueInput"] [contenteditable="true"],textarea[placeholder*="文心"]',
            send: '.dialogue-send-button,[class^="sendButton_"],[class^="send-btn_"]',
            user: '[class*="questionContent_"],[class*="question-content_"],.dialogue-question',
            bot: '[class*="answerContent_"],[class*="answer-content_"],.dialogue-answer'
        }
    };

    try {
        const site = request && Object.prototype.hasOwnProperty.call(sites, request.id) && sites[request.id];
        const validOrigin = () => window === window.top && location.origin === request.origin &&
            site.hosts.some(host => request.origin === "https://" + host);
        if (!site || !validOrigin()) return result("changed");
        const {action, nonce} = request;
        const doubao = request.id === "doubao";
        const key = Symbol.for("chino.island.web.turn");
        const turn = window[key];
        if (action !== "probe" && (typeof nonce !== "string" || !nonce || nonce.length > 256)) return result("changed");
        if (action !== "probe" && action !== "fill" &&
            (!turn || turn.nonce !== nonce || turn.origin !== request.origin || turn.id !== request.id)) return result("changed");

        const ignored = 'aside,nav,[role="navigation"],[role="search"],[aria-hidden="true"],[hidden],[inert],template';
        const excluded = 'script,style,noscript,svg,button,[role="button"],[role="toolbar"],[aria-hidden="true"],[hidden],.sr-only,.visually-hidden,thoughts-container,thinking-panel,.ds-think-content,[class*="thinking" i],[data-testid*="thinking" i],[data-testid*="reasoning" i]';
        const users = site.user + ',[data-message-author-role="user"],[data-role="user"],[data-testid="user-message"],.user-message';
        const replies = site.bot + ',[data-message-author-role="assistant"],[data-role="assistant"],[data-testid="assistant-message"],.assistant-message';
        const clean = text => text.replace(/[\u200b\ufeff]/g, "").replace(/\s+/g, " ").trim();
        const displayed = node => node.isConnected && node.getClientRects().length && getComputedStyle(node).visibility === "visible" &&
            (!node.checkVisibility || node.checkVisibility({checkOpacity:true, checkVisibilityCSS:true}));
        const shown = node => displayed(node) && !node.closest(ignored);
        const visible = (selector, root = document) => Array.from(root.querySelectorAll(selector)).filter(shown);
        const outer = list => list.filter(item => !list.some(other => other !== item && other.contains(item)));
        const disabled = item => !!item.closest(':disabled,[aria-disabled="true"],.disabled,[data-disabled="true"],.hy-chat-input-send-btn--disabled');
        const dialog = '[role="dialog"],[aria-modal="true"],dialog[open]';
        const login = 'input[type="password"],[autocomplete="one-time-code"],[data-testid="login-modal"],.login-modal,.login-dialog,[role="dialog"][aria-label*="登录"],[role="dialog"][aria-label*="sign in" i]';
        if (/\/(?:login|sign-?in|auth|passport)(?:\/|$)/i.test(location.pathname) || visible(login).length)
            return result("login");
        // A guest also sees the empty editor. Login controls can be in the
        // sidebar, which is intentionally excluded from message detection.
        if (doubao && Array.from(document.querySelectorAll(
            'button,[role="button"],a[href*="login"],[data-testid="login_button"],[data-testid="login-button"]'
        )).some(el => displayed(el) && !el.closest('[hidden],[inert],[aria-hidden="true"],[contenteditable="true"],' + users + ',' + replies) &&
            (el.matches('[data-testid="login_button"],[data-testid="login-button"]') ||
                /^(?:登\s*录|立即登录|登录\s*[/／]\s*注册|登录后使用|sign in|log in)$/i.test(label(el)))))
            return result("login");
        if (visible(dialog).length) return result("busy");
        const editorSelector = [site.editor, site.fallbackEditor,
            'textarea[placeholder*="消息"],textarea[placeholder*="提问"],textarea[placeholder*="Message" i],textarea[placeholder*="Ask " i],[role="textbox"][contenteditable="true"][aria-label*="消息"]'].filter(Boolean).join(",");
        const editors = visible(editorSelector).filter(el =>
            (el instanceof HTMLTextAreaElement || el.isContentEditable) && !el.readOnly && !disabled(el) &&
            !el.closest('a,header,[role="combobox"],[aria-readonly="true"]') &&
            !/搜索|search|phone|password|mobile|登录|验证码/i.test([el.getAttribute("placeholder"), el.getAttribute("aria-label")].join(" ")));
        const box = editors.length === 1 ? editors[0] : null;
        const nativeBox = box instanceof HTMLTextAreaElement;
        const engine = doubao && box && box.closest('#input-engine-container');
        const editorHost = engine || (doubao && box && box.parentElement.closest('[data-testid="chat_input_input"]'));
        const extra = () => engine && !!visible('[data-attachment],[data-testid="attachment"],[data-testid="file_card"],.image-preview,.file-preview,.file-card,.quote-content,.mention-node,[class*="attachment-item-"],[class*="quote-content-"],[class*="image-preview-"],[aria-label="删除附件"],[aria-label="移除附件"]', engine).length;
        function editorText() {
            if (nativeBox) return box.value;
            const value = box.innerText;
            // Some Qianwen versions place their hint inside the editable.
            if (request.id === "qwen" && /^向千问提问[.。…]*$/.test(clean(value)) &&
                visible('[contenteditable="false"]',box).some(el => clean(el.innerText) === clean(value))) return "";
            return value;
        }
        const editorBlank = () => !clean(editorText()) && !box.querySelector('img,video,audio,[data-attachment]');
        const rendered = sel => visible(sel).filter(node => !node.closest(excluded + ',pre,code,[contenteditable="true"]'));
        const noHistory = () => !rendered(users).length && !rendered(replies).length &&
            (!doubao || !rendered('.list_items > .v_list_row [data-testid="message_text_content"]').length);
        // A generic message placeholder and an ordinary "Submit" button can
        // belong to a feedback form. Check before writing and again at send.
        function chatEditor() {
            return box.matches(site.editor) || !!box.closest('#chat-box,.chat-input,[data-testid="chat-input"],[data-testid="chat-composer"],[data-testid="chat-input-container"]');
        }
        const stopButtons = () => visible('button,[role="button"],[data-testid="chat_input_stop_button"]').filter(el =>
            ((action === "read" || action === "stop") ? inOriginalComposer(el) : nearInput(el)) &&
            (el.matches('[data-testid="stop-button"],[data-testid="chat_input_stop_button"],[data-testid="stop-generating-button"]') ||
             /^(?:停止(?:生成|回答|输出|响应)|stop(?: generating| response| generation| streaming| responding))$/i.test(label(el))));
        function label(el) {
            return clean(el.getAttribute("aria-label") || el.getAttribute("title") || el.innerText || "");
        }
        function checkEditor() {
            if (stopButtons().length) return "busy";
            if (editors.length > 1) return "changed";
            if (box) {
                if (!chatEditor() && !visible(site.send).some(nearInput)) return "missing";
                return editorBlank() && !extra() ? "ready" : "draft";
            }
            return visible('a[href*="/login"],a[href*="/signin"],[data-testid="login-button"],[aria-label="登录"],[aria-label="Sign in" i]').length
                ? "login" : "missing";
        }
        if (action === "probe") return result(checkEditor());

        // Only a single, enabled send control in the composer can be clicked.
        // Some versions of DeepSeek use an unlabeled icon. In that case require
        // the same disabled icon to become enabled in response to this fill.
        function control(el) {
            return el instanceof HTMLElement && !el.closest('a[href],header,pre,code,' + users + ',' + replies);
        }
        function inOriginalComposer(el) {
            return control(el) && turn.composer.isConnected && turn.composer.contains(el) &&
                el.closest("form") === turn.form && !turn.box.contains(el);
        }
        function composer(el) {
            if (!box || !control(el) || box.contains(el)) return null;
            const form = box.closest("form");
            if (el.closest("form") !== form) return null;
            if (engine) {
                if (engine.contains(el)) return engine;
                const enclosing = engine.closest('form,#chat-box');
                return enclosing && enclosing.contains(el) ? enclosing : null;
            }
            if (form) return form;
            let parent = box.parentElement;
            for (let n = 0; parent && n < 9 && parent !== document.body; n++, parent = parent.parentElement) {
                if (parent.contains(el)) return parent;
            }
            return null;
        }
        function nearInput(el) { return !!composer(el); }
        const deepIcons = () => request.id !== "deepseek" ? [] :
            visible('.ds-icon-button[role="button"]').filter(el => nearInput(el) && !label(el));
        function sendButtons() {
            const explicit = [site.send, site.fallbackSend,'[data-testid="send-button"],[data-test-id="send-button"]'].filter(Boolean).join(",");
            const buttons = visible(explicit + ',button,[role="button"]').filter(el => {
                if (!nearInput(el) || disabled(el) || el.querySelector(':disabled,[aria-disabled="true"]')) return false;
                // The send slot can be mounted before its interactive child.
                // A zero-height slot still has a client rect in Chromium.
                if (doubao && el.matches(".send-btn-wrapper") &&
                    (!el.offsetWidth || !el.offsetHeight ||
                     (!el.matches('button,[role="button"],[data-testid="chat_input_send_button"]') &&
                      (!el.childElementCount || el.querySelector('button,[role="button"]'))))) return false;
                const description = label(el);
                if (description) return /^(?:发送(?:消息|问题|信息)?|提问|送出|send(?: message| prompt)?|submit(?: message| prompt)?)(?:\s*[（(]?(?:ctrl\+)?enter[）)]?)?$/i.test(description);
                return el.matches(explicit);
            });
            if (!buttons.length) return deepIcons().filter(el => turn.icons.includes(el) && !disabled(el));
            return buttons.filter(button => !buttons.some(child => child !== button && button.contains(child)));
        }
        if (action === "fill") {
            if (turn && turn.nonce === nonce) return result("changed");
            const status = checkEditor();
            if (status !== "ready") return result(status);
            if (!noHistory()) return result("draft");
            if (typeof request.prompt !== "string" || !clean(request.prompt) || request.prompt.length > 65536)
                return result("error");
            const prompt = request.prompt.replace(/\r\n?/g, "\n");
            const draft = {nonce, id:request.id, origin:request.origin, url:location.href,
                box, editorHost, form:box.closest("form"), prompt:clean(prompt), icons:deepIcons().filter(disabled), sent:false};
            box.focus({preventScroll:true});
            if (!validOrigin() || location.href !== draft.url || document.activeElement !== box || !editorBlank() || extra())
                return result("changed");
            if (nativeBox) {
                // Use the browser's setter and bubbling input event for controlled textareas.
                Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, "value").set.call(box, prompt);
                box.dispatchEvent(new InputEvent("input", {bubbles:true, inputType:"insertText", data:prompt}));
            } else {
                // insertText preserves the editor's own input/undo handling. Never
                // insert HTML or replace the page's rich-text nodes directly.
                const selection = window.getSelection();
                const paragraph = doubao && box.matches(".ProseMirror") &&
                    box.querySelector(':scope > p:only-child');
                selection.collapse(paragraph || box, 0);
                if (!document.execCommand("insertText", false, prompt)) return result("error");
            }
            draft.filledText = editorHost && !box.isConnected ? prompt : editorText();
            window[key] = draft;
            return result("filled");
        }
        if (action === "send") {
            if (turn.sent || turn.url !== location.href || !noHistory()) return result("changed");
            // Reconciliation can replace the rich editor after input. Wait
            // for the single replacement inside the original, unchanged
            // engine. Never type again and never submit a different draft.
            if (doubao && turn.editorHost) {
                if (!turn.editorHost.isConnected || editors.length > 1) return result("changed");
                if (!box) return result("waiting");
                if (editorHost !== turn.editorHost || box.closest("form") !== turn.form || extra() ||
                    (turn.box !== box && (turn.box.isConnected || !box.matches(site.editor)))) return result("changed");
                turn.box = box;
            }
            if (!box || turn.box !== box || editorText() !== turn.filledText || clean(turn.filledText) !== turn.prompt)
                return result("changed");
            if (stopButtons().length) return result("busy");
            const candidates = sendButtons();
            if (!candidates.length) return result("waiting");
            if (candidates.length !== 1 || !validOrigin() ||
                (!chatEditor() && !candidates[0].matches(site.send))) return result("changed");
            // Many sites remove or disable the editor while the answer is
            // streaming. Retain exactly the scope of the actual send button.
            turn.form = box.closest("form");
            turn.composer = composer(candidates[0]);
            if (!turn.composer) return result("changed");
            turn.sent = true;
            turn.sentAt = performance.now();
            candidates[0].click();
            return result("sent");
        }
        if ((action !== "read" && action !== "stop") || !turn.sent || turn.stopped) return result("changed");

        // Doubao may allocate a temporary chat route, then replace it with
        // the server route before the first reply. Remain in this document,
        // allow exactly one settlement and verify the user bubble again.
        const settling = turn.url !== location.href && turn.moved;
        if (turn.url !== location.href) {
            if (turn.answered) return result("changed");
            if (settling) {
                const chatPath = path => /^\/chat(?:\/[^/]*)?\/?$/.test(path);
                if (!doubao || action !== "read" || turn.settled || !turn.confirmed ||
                    performance.now() - turn.sentAt > 15000 ||
                    !chatPath(new URL(turn.url).pathname) || !chatPath(location.pathname))
                    return result("changed");
                turn.settled = true;
            }
            turn.moved = true;
            turn.url = location.href;
        }

        function textOf(node) {
            if (!node.querySelector(excluded)) return node.innerText.trim();
            // Read only rendered lines of this message. In particular, thoughts,
            // copy / retry controls and accessible-only labels are not responses.
            let text = "";
            function visit(el) {
                if (el.matches(excluded) || !shown(el)) return;
                const block = /^(block|list-item|table-row|flex|grid)$/.test(getComputedStyle(el).display);
                if (block && text && !text.endsWith("\n")) text += "\n";
                for (const child of el.childNodes) {
                    if (child.nodeType === Node.TEXT_NODE) text += child.nodeValue;
                    else if (child.nodeType === Node.ELEMENT_NODE) visit(child);
                }
                if (el.tagName === "BR" || (block && !text.endsWith("\n"))) text += "\n";
            }
            visit(node);
            return text.trim();
        }
        const authored = outer(rendered(users));
        if (!authored.length) return result(turn.confirmed ? "changed" : "waiting");
        if (authored.length !== 1) return result("changed");
        const question = authored[0];
        if (settling && !question.matches('[data-testid="send_message"]')) return result("changed");
        const parts = visible('.query-text,.question-text-card,.user-content,.hyc-content-text,[data-testid="message_text_content"],user-query-content', question);
        const echo = clean(textOf(parts.length === 1 ? parts[0] : question));
        if (!echo) return result("waiting");
        if (echo !== turn.prompt && echo.replace(/^(?:You said|You|你说|您说)[：:\s]+/i, "") !== turn.prompt)
            return result("changed");
        turn.confirmed = true;
        const stops = stopButtons();
        if (action === "stop") {
            if (stops.length !== 1 || disabled(stops[0]) || !validOrigin()) return result("missing");
            turn.stopped = true;
            stops[0].click();
            return result("ready");
        }
        const responses = outer(rendered(replies).filter(el => !question.contains(el) && !el.contains(question) &&
            (question.compareDocumentPosition(el) & Node.DOCUMENT_POSITION_FOLLOWING)));
        if (!responses.length) return result("waiting");
        if (responses.length !== 1) return result("changed");
        const response = responses[0];
        const content = outer(visible('.markdown,.markdown-body,.ds-markdown,.tongyi-markdown,.hyc-content-md,message-content,[data-testid="message_text_content"]', response)
            .filter(el => !el.closest(excluded)));
        if (doubao && response.matches('[data-testid="receive_message"]') &&
            response.querySelector('[data-testid="message_content"]') && !content.length) return result("waiting");
        const text = (content.length ? content.map(textOf).join("\n") : textOf(response)).trim();
        if (!text || clean(text) === turn.prompt) return result("waiting");
        if (!validOrigin() || turn.url !== location.href || text.length > 65536) return result("changed");
        const streaming = '[aria-busy="true"],[data-is-streaming="true"],[data-streaming="true"],.ds-loading';
        turn.answered = true;
        return {state:"answer", text, generating:!!(stops.length || response.closest(streaming) || visible(streaming,response).length)};
    } catch (_) {
        return {state:"error"};
    }
})

