// node work/tests/IslandChatPageTests.js  (requires Playwright and Edge)
// Every URL is fulfilled locally. The isolated browser is offline, never
// opens a real account and only interacts with synthetic HTML fixtures.
"use strict";
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const {chromium} = require("playwright");
const script = fs.readFileSync(path.resolve(__dirname, "../IslandChatPage.js"), "utf8");
const cases = [
    ["qwen", "www.qianwen.com", '<div role="textbox" contenteditable="true"></div>', '<button class="send-btn"></button>',
        'class="question-text-card"', 'class="tongyi-markdown"'],
    ["doubao", "www.doubao.com", '<textarea data-testid="chat_input_input"></textarea>', '<button data-testid="chat_input_send_button"></button>',
        'data-testid="send_message"', 'data-testid="receive_message"'],
    ["deepseek", "chat.deepseek.com", '<textarea id="chat-input"></textarea>', '<div class="ds-icon-button" aria-disabled="true" role="button"></div>',
        'class="ds-message"', 'class="ds-markdown"'],
    ["gemini", "gemini.google.com", '<rich-textarea><div class="ql-editor" contenteditable="true"><p><br></p></div></rich-textarea>', '<button aria-label="Send message"></button>',
        'class="query-text"', 'class="model-response"'],
    ["copilot", "copilot.microsoft.com", '<textarea id="userInput"></textarea>', '<button aria-label="Submit"></button>',
        'data-content="user"', 'data-testid="response-message"'],
    ["claude", "claude.ai", '<div contenteditable="true" class="ProseMirror"></div>', '<button data-testid="send-button"></button>',
        'data-testid="user-message"', 'class="font-claude-response"'],
    ["kimi", "www.kimi.com", '<div class="chat-input-editor" contenteditable="true"></div>', '<div class="send-button-container"></div>',
        'class="chat-content-item-user"', 'class="chat-content-item-assistant"'],
    ["minimax", "agent.minimax.cn", '<div class="tiptap" contenteditable="true"></div>', '<button data-testid="send-message"></button>',
        'class="message-user"', 'class="message-assistant"'],
    ["yuanbao", "yuanbao.tencent.com", '<div contenteditable="true" class="ql-editor"></div>', '<button class="hyc-send-button"></button>',
        'class="agent-chat__bubble--human"', 'class="agent-chat__bubble--ai"'],
    ["wenxin", "wenxin.baidu.com", '<textarea id="dialogue-input"></textarea>', '<button class="dialogue-send-button"></button>',
        'class="dialogue-question"', 'class="dialogue-answer"']
];

async function run() {
    const browser = await chromium.launch({channel:"msedge", headless:true, args:["--disable-background-networking","--disable-sync"]});
    let count = 0;
    try {
        const context = await browser.newContext({offline:true, serviceWorkers:"block"});
        await context.route("**/*", route => route.fulfill({status:200,contentType:"text/html",
            body:"<!doctype html><html><head><style>button,[role=button],.send-button-container,[contenteditable]{display:block;width:140px;min-height:28px}</style></head><body></body></html>"}));
        const page = await context.newPage();
        const prompt = '测试问题 "<script>1</script>" & 😀\n第二行';
        let current, nonce = 0;
        async function start(item = cases[1]) {
            const [id, host, editor, send, user, bot] = item;
            const origin = "https://" + host;
            current = {id, origin, nonce:"case-" + ++nonce};
            await page.goto(origin + "/");
            await page.evaluate(({editor, send, user, bot}) => {
                document.body.innerHTML = '<main><section id="turns"></section><div id="chat-box">' + editor + send + '</div></main>';
                const field = document.querySelector("textarea,[contenteditable]");
                const submit = document.querySelector("#chat-box").lastElementChild;
                const turns = document.querySelector("#turns");
                window.clicks = 0;
                window.insert = (role,text) => {
                    turns.insertAdjacentHTML("beforeend","<div " + (role === "user" ? user : bot) + "></div>");
                    turns.lastChild.textContent = text;
                };
                field.addEventListener("input", () => submit.removeAttribute("aria-disabled"));
                submit.addEventListener("click", () => {
                    window.clicks++;
                    const value = field.tagName === "TEXTAREA" ? field.value : field.innerText;
                    field.value = ""; field.textContent = "";
                    window.insert("user", value);
                    history.replaceState(null,"","/chat/fixture");
                });
            }, {editor,send,user,bot});
        }
        const call = (action, extra = {}) => page.evaluate(script + "(" +
            JSON.stringify({...current, action, ...(action === "fill" ? {prompt} : {}), ...extra}) + ")");
        async function check(action, state, extra) {
            const response = await call(action,extra);
            assert.equal(response.state, state, current.id + " #" + nonce + " " + action + " expected " + state + " got " + response.state);
            if (state !== "answer") assert.ok(!("text" in response));
            count++;
            return response;
        }
        for (const item of cases) {
            await start(item);
            await check("probe","ready");
            await check("fill","filled");
            await check("send","sent");
            await check("send","changed");
            assert.equal(await page.evaluate(() => window.clicks),1);
            await check("read","waiting");
            await page.evaluate(() => {
                window.insert("bot","答复");
                const reply = document.querySelector("#turns").lastChild;
                reply.setAttribute("aria-busy","true");
                reply.insertAdjacentHTML("beforeend",'<span class="thinking">思考片段</span><button>复制</button><span hidden>隐藏内容</span>');
            });
            let response = await check("read","answer");
            assert.equal(response.text,"答复");assert.equal(response.generating,true);
            await page.evaluate(() => document.querySelector("#turns").lastChild.removeAttribute("aria-busy"));
            response = await check("read","answer");
            assert.equal(response.text,"答复");assert.equal(response.generating,false);
            await check("read","changed",{nonce:"foreign"});
            await page.evaluate(() => history.replaceState(null,"","/chat/elsewhere"));
            await check("read","changed");
        }

        await start(["doubao","www.doubao.com",'<div id="input-engine-container"><div class="tiptap ProseMirror" contenteditable="true"><p class="is-empty is-editor-empty"><br></p></div></div>',
            '<div role="button" class="send-btn-wrapper"><button data-testid="chat_input_send_button"></button></div>',
            'data-testid="send_message"', 'data-testid="receive_message"']);
        await check("probe","ready");
        await check("fill","filled");
        await check("send","sent");
        await page.evaluate(() => window.insert("bot","独立问答"));
        assert.equal((await check("read","answer")).text,"独立问答");

        // The server can replace the provisional route before returning
        // the first tokens. Require the single matching question throughout.
        await start();
        await check("fill","filled");
        await check("send","sent");
        await check("read","waiting");
        await page.evaluate(() => {
            history.replaceState(null,"","/chat/1234567890");
            window.insert("bot","");
            document.querySelector("#turns").lastChild.innerHTML =
                '<div data-testid="message_content"></div><span>操作栏</span>';
        });
        await check("read","waiting");
        await page.evaluate(() => {
            document.querySelector('[data-testid="message_content"]').innerHTML =
                '<div data-testid="message_text_content">58</div>';
        });
        assert.equal((await check("read","answer")).text,"58");
        assert.equal(await page.evaluate(() => window.clicks),1);
        await page.evaluate(() => history.replaceState(null,"","/chat/another"));
        await check("read","changed");
        await start();
        await check("fill","filled");await check("send","sent");await check("read","waiting");
        await page.evaluate(() => {
            history.replaceState(null,"","/chat/other");
            document.querySelector("#turns").firstChild.textContent = "unrelated";
            window.insert("bot","unrelated reply");
        });
        await check("read","changed");

        // The guest page can have a usable-looking editor and a login button
        // in the sidebar. Do not write into it, even on a direct fill.
        await start();
        await page.evaluate(() => document.body.insertAdjacentHTML("beforeend",'<aside><button>登 录</button></aside>'));
        await check("probe","login");
        await check("fill","login");
        assert.equal(await page.inputValue("textarea"),"");
        async function startRich() {
            await start();
            await page.evaluate(() => {
                const group = document.querySelector("#chat-box");
                group.id = "input-engine-container";
                group.innerHTML = '<div data-testid="chat_input_input"><div class="tiptap ProseMirror" contenteditable="true">' +
                    '<p class="is-empty is-editor-empty"><br></p></div></div><div class="send-btn-wrapper"></div>';
                const turns = document.querySelector("#turns");
                turns.className = "list_items";
                window.inputs = 0;
                group.addEventListener("input", () => { window.inputs++; });
                window.enableSend = () => {
                    const slot = group.querySelector(".send-btn-wrapper");
                    slot.innerHTML = '<button data-testid="chat_input_send_button" aria-label="发送 (Enter)"></button>';
                    slot.firstChild.onclick = () => {
                        window.clicks++;
                        turns.innerHTML = '<div class="v_list_row"><div><div data-testid="message_text_content"></div>今天</div>' +
                            '<div class="message-action-bar-mock"></div></div>';
                        turns.querySelector("[data-testid]").innerText = group.querySelector(".ProseMirror").innerText;
                        slot.innerHTML = '<button data-testid="chat_input_stop_button"></button>';
                        history.replaceState(null,"","/chat/rich");
                    };
                };
            });
        }
        await startRich();
        await check("fill","filled",{prompt:"本次输入"});
        await page.evaluate(() => {
            window.detachedBox = document.querySelector(".ProseMirror");
            window.detachedBox.remove();
        });
        await check("send","waiting");
        await page.evaluate(() => {
            document.querySelector('[data-testid="chat_input_input"]').append(window.detachedBox.cloneNode(true));
            document.querySelector("main").insertAdjacentHTML("beforeend",'<button onclick="window.clicks++">发送</button>');
        });
        await check("send","waiting");
        await page.evaluate(() => window.enableSend());
        await check("send","sent");
        await check("send","changed");
        await check("read","waiting");
        assert.deepEqual(await page.evaluate(() => [window.inputs,window.clicks]),[1,1]);
        await page.evaluate(() => {
            document.querySelector("#turns").insertAdjacentHTML("beforeend",'<div class="v_list_row"><div class="mergedSelectionScope-mock">' +
                '<div class="thinking">推理信息</div><div data-testid="message_text_content">正文<button>复制</button></div></div>' +
                '<div class="suggestions">推荐问题</div></div>');
        });
        const pending = await check("read","answer");
        assert.equal(pending.generating,true);
        assert.equal(pending.text,"正文");
        await page.evaluate(() => document.querySelector('[data-testid="chat_input_stop_button"]').remove());
        assert.equal((await check("read","answer")).generating,false);
        await startRich();
        await page.evaluate(() => document.querySelector("#input-engine-container").insertAdjacentHTML("afterbegin",'<div class="image-preview">附件</div>'));
        await check("fill","draft");
        assert.equal(await page.evaluate(() => window.inputs),0);
        await startRich();
        await check("fill","filled");
        await page.evaluate(() => {
            const group = document.querySelector("#input-engine-container");
            group.replaceWith(group.cloneNode(true));
        });
        await check("send","changed");
        assert.equal(await page.evaluate(() => window.clicks),0);
        await start();
        await check("fill","filled");
        await page.evaluate(() => {
            document.querySelector("button").remove();
            document.querySelector("main").insertAdjacentHTML("beforeend",'<form><button>发送</button></form>');
        });
        await check("send","waiting");
        await start();
        await check("probe","changed",{origin:"https://www.doubao.com.evil.invalid"});
        await check("probe","changed",{id:"qwen"});
        await page.evaluate(() => document.querySelector("textarea").value = "未发送草稿");
        await check("fill","draft");
        await start();
        await page.evaluate(() => window.insert("user","旧对话"));
        await check("probe","ready");
        await check("fill","draft");
        await start();
        await page.evaluate(() => document.body.insertAdjacentHTML("beforeend",'<div role="dialog"><input type="password"></div>'));
        await check("probe","login");
        await start();
        await check("fill","filled");
        await page.evaluate(() => document.querySelector("textarea").value = "人工修改");
        await check("send","changed");
        await start();
        await check("fill","filled");
        await page.evaluate(() => document.querySelector("#chat-box").insertAdjacentHTML("beforeend",'<button>发送</button>'));
        await check("send","changed");
        assert.equal(await page.evaluate(() => window.clicks),0);
        await start();
        await check("fill","filled");
        await page.evaluate(() => document.querySelector("button").disabled = true);
        await check("send","waiting");
        await page.evaluate(() => document.querySelector("button").disabled = false);
        await check("send","sent");
        await page.evaluate(() => {
            window.insert("bot","本次回答");
            window.insert("user","另一个问题");
            window.insert("bot","其他回答");
        });
        await check("read","changed");
        await start();
        await check("fill","filled");
        await check("send","sent");
        await page.evaluate(() => {
            document.querySelector("#turns").firstChild.textContent = "另一问题";
            window.insert("bot","不属于这次的回答");
        });
        await check("read","changed");
        await start();
        await check("fill","filled");
        await check("send","sent");
        await check("stop","missing");
        await page.evaluate(() => {
            const stop = document.createElement("button");
            stop.textContent = "停止生成";
            stop.onclick = () => window.stops = (window.stops || 0) + 1;
            document.querySelector("#chat-box").appendChild(stop);
        });
        await check("stop","changed",{nonce:"foreign"});
        await check("stop","ready");
        await check("stop","changed");
        assert.equal(await page.evaluate(() => window.stops),1);

        // Same origin, wrong feature: neither generic fields nor the presence
        // of a matching button in another form must expose the prompt.
        await start();
        await page.evaluate(() => {
            document.body.innerHTML = '<form><textarea placeholder="Message"></textarea><button>Submit</button></form>' +
                '<form><button data-testid="chat_input_send_button">发送</button></form>';
        });
        await check("probe","missing");
        await check("fill","missing");
        assert.equal(await page.inputValue("textarea"),"");
        await start(cases[0]);
        await page.evaluate(() => {
            document.querySelector("#chat-box").removeAttribute("id");
            document.querySelector("button").innerText = "发送";
        });
        await check("fill","missing");
        await start();
        await page.evaluate(() => {
            document.querySelector("#chat-box").removeAttribute("id");
            const field = document.querySelector("textarea");
            field.removeAttribute("data-testid");
            field.placeholder = "消息";
        });
        await check("fill","filled");
        await page.evaluate(() => {
            const send = document.querySelector("button");
            send.removeAttribute("data-testid");
            send.textContent = "发送";
        });
        await check("send","changed");
        assert.equal(await page.evaluate(() => window.clicks),0);
        // A delayed stream can outlive its disabled/removed input. Keep the
        // original form (or composer div) as the only permissible stop scope.
        for (const useForm of [true,false]) {
            await start();
            if (useForm) await page.evaluate(() => {
                const group = document.querySelector("#chat-box");
                const form = document.createElement("form");
                group.replaceWith(form);
                form.appendChild(group);
                form.onsubmit = event => event.preventDefault();
            });
            await check("fill","filled");
            await check("send","sent");
            await page.evaluate(useForm => {
                window.insert("bot","仍在生成");
                const field = document.querySelector("textarea");
                if (useForm) field.disabled = true;
                else field.remove();
                const stop = document.createElement("button");
                stop.textContent = "停止生成";
                stop.type = "button";
                stop.onclick = () => window.stops = 1;
                document.querySelector(useForm ? "form" : "#chat-box").appendChild(stop);
                document.querySelector("main").insertAdjacentHTML("beforeend",'<form><button>停止生成</button></form>');
            },useForm);
            assert.equal((await check("read","answer")).generating,true);
            if (useForm) {
                await new Promise(resolve => setTimeout(resolve,2200));
                assert.equal((await check("read","answer")).generating,true);
                await check("stop","ready");
                assert.equal(await page.evaluate(() => window.stops),1);
            } else {
                await page.evaluate(() => document.querySelector("#chat-box button:last-child").remove());
                assert.equal((await check("read","answer")).generating,false);
                await check("stop","missing");
            }
        }
        console.log("PASS " + count + " state checks, " + cases.length + " synthetic providers in isolated Edge, no account access.");
    } finally {
        await browser.close();
    }
}
run().catch(e => {console.error(e);process.exitCode=1;});

