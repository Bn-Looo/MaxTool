
(() => {
  "use strict";

  // Graphics are generated from the approved MaxTool drawing; no hardware APIs or timers.
  const art = {"keyboard":"<div class=\"keydeck\"><div class=\"kbcase\" role=\"img\" aria-label=\"物理键盘位置图\"><div class=\"kbtrim\">MAXTOOL <div><i></i> 按键组合 · 键盘</div></div><div class=\"keybed\"><div class=\"keymain\"><div class=\"krow\"><span class=\"keycap \" data-key=\"Esc\" style=\"--s:4\">Esc</span><span style=\"grid-column:span 2\"></span><span class=\"keycap \" data-key=\"F1\" style=\"--s:4\">F1</span><span class=\"keycap \" data-key=\"F2\" style=\"--s:4\">F2</span><span class=\"keycap \" data-key=\"F3\" style=\"--s:4\">F3</span><span class=\"keycap \" data-key=\"F4\" style=\"--s:4\">F4</span><span style=\"grid-column:span 2\"></span><span class=\"keycap \" data-key=\"F5\" style=\"--s:4\">F5</span><span class=\"keycap \" data-key=\"F6\" style=\"--s:4\">F6</span><span class=\"keycap \" data-key=\"F7\" style=\"--s:4\">F7</span><span class=\"keycap \" data-key=\"F8\" style=\"--s:4\">F8</span><span style=\"grid-column:span 2\"></span><span class=\"keycap \" data-key=\"F9\" style=\"--s:4\">F9</span><span class=\"keycap \" data-key=\"F10\" style=\"--s:4\">F10</span><span class=\"keycap \" data-key=\"F11\" style=\"--s:4\">F11</span><span class=\"keycap \" data-key=\"F12\" style=\"--s:6\">F12</span></div><div class=\"krow\"><span class=\"keycap \" data-key=\"`\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">~</span>`</span></span><span class=\"keycap \" data-key=\"1\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">!</span>1</span></span><span class=\"keycap \" data-key=\"2\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">@</span>2</span></span><span class=\"keycap \" data-key=\"3\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">#</span>3</span></span><span class=\"keycap \" data-key=\"4\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">$</span>4</span></span><span class=\"keycap \" data-key=\"5\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">%</span>5</span></span><span class=\"keycap \" data-key=\"6\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">^</span>6</span></span><span class=\"keycap \" data-key=\"7\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">&amp;</span>7</span></span><span class=\"keycap \" data-key=\"8\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">*</span>8</span></span><span class=\"keycap \" data-key=\"9\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">(</span>9</span></span><span class=\"keycap \" data-key=\"0\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">)</span>0</span></span><span class=\"keycap \" data-key=\"−\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">_</span>−</span></span><span class=\"keycap \" data-key=\"=\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">+</span>=</span></span><span class=\"keycap lg\" data-key=\"Backspace\" style=\"--s:8\">Backspace</span></div><div class=\"krow\"><span class=\"keycap lg\" data-key=\"Tab\" style=\"--s:6\">Tab</span><span class=\"keycap \" data-key=\"Q\" style=\"--s:4\">Q</span><span class=\"keycap \" data-key=\"W\" style=\"--s:4\">W</span><span class=\"keycap \" data-key=\"E\" style=\"--s:4\">E</span><span class=\"keycap \" data-key=\"R\" style=\"--s:4\">R</span><span class=\"keycap \" data-key=\"T\" style=\"--s:4\">T</span><span class=\"keycap \" data-key=\"Y\" style=\"--s:4\">Y</span><span class=\"keycap \" data-key=\"U\" style=\"--s:4\">U</span><span class=\"keycap \" data-key=\"I\" style=\"--s:4\">I</span><span class=\"keycap \" data-key=\"O\" style=\"--s:4\">O</span><span class=\"keycap \" data-key=\"P\" style=\"--s:4\">P</span><span class=\"keycap \" data-key=\"[\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">{</span>[</span></span><span class=\"keycap \" data-key=\"]\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">}</span>]</span></span><span class=\"keycap \" data-key=\"\\\" style=\"--s:6\"><span class=\"keypair\"><span class=\"sym\">|</span>\\</span></span></div><div class=\"krow\"><span class=\"keycap lg\" data-key=\"CapsLock\" style=\"--s:7\">Caps</span><span class=\"keycap \" data-key=\"A\" style=\"--s:4\">A</span><span class=\"keycap \" data-key=\"S\" style=\"--s:4\">S</span><span class=\"keycap \" data-key=\"D\" style=\"--s:4\">D</span><span class=\"keycap \" data-key=\"F\" style=\"--s:4\">F</span><span class=\"keycap \" data-key=\"G\" style=\"--s:4\">G</span><span class=\"keycap \" data-key=\"H\" style=\"--s:4\">H</span><span class=\"keycap \" data-key=\"J\" style=\"--s:4\">J</span><span class=\"keycap \" data-key=\"K\" style=\"--s:4\">K</span><span class=\"keycap \" data-key=\"L\" style=\"--s:4\">L</span><span class=\"keycap \" data-key=\";\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">:</span>;</span></span><span class=\"keycap \" data-key=\"'\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">&quot;</span>'</span></span><span class=\"keycap lg\" data-key=\"Enter\" style=\"--s:9\">Enter</span></div><div class=\"krow\"><span class=\"keycap lg\" data-key=\"Shift\" style=\"--s:9\">Shift</span><span class=\"keycap \" data-key=\"Z\" style=\"--s:4\">Z</span><span class=\"keycap \" data-key=\"X\" style=\"--s:4\">X</span><span class=\"keycap \" data-key=\"C\" style=\"--s:4\">C</span><span class=\"keycap \" data-key=\"V\" style=\"--s:4\">V</span><span class=\"keycap \" data-key=\"B\" style=\"--s:4\">B</span><span class=\"keycap \" data-key=\"N\" style=\"--s:4\">N</span><span class=\"keycap \" data-key=\"M\" style=\"--s:4\">M</span><span class=\"keycap \" data-key=\",\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">&lt;</span>,</span></span><span class=\"keycap \" data-key=\".\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">&gt;</span>.</span></span><span class=\"keycap \" data-key=\"/\" style=\"--s:4\"><span class=\"keypair\"><span class=\"sym\">?</span>/</span></span><span class=\"keycap \" data-key=\"ShiftR\" style=\"--s:11\">Shift</span></div><div class=\"krow\"><span class=\"keycap \" data-key=\"Ctrl\" style=\"--s:5\">Ctrl</span><span class=\"keycap \" data-key=\"Win\" style=\"--s:5\">Win</span><span class=\"keycap \" data-key=\"Alt\" style=\"--s:5\">Alt</span><span class=\"keycap space\" data-key=\"Space\" style=\"--s:25\">Space</span><span class=\"keycap \" data-key=\"AltR\" style=\"--s:5\">Alt</span><span class=\"keycap \" data-key=\"Fn\" style=\"--s:5\">Fn</span><span class=\"keycap \" data-key=\"Menu\" style=\"--s:5\">Menu</span><span class=\"keycap \" data-key=\"CtrlR\" style=\"--s:5\">Ctrl</span></div></div><div class=\"keyaux\"><div class=\"krow\"><span class=\"keycap \" data-key=\"PrtSc\" style=\"--s:4\">PrtSc</span><span class=\"keycap \" data-key=\"ScrLk\" style=\"--s:4\">ScrLk</span><span class=\"keycap \" data-key=\"Pause\" style=\"--s:4\">Pause</span></div><div class=\"krow\"><span class=\"keycap \" data-key=\"Insert\" style=\"--s:4\">Ins</span><span class=\"keycap \" data-key=\"Home\" style=\"--s:4\">Home</span><span class=\"keycap \" data-key=\"PgUp\" style=\"--s:4\">PgUp</span></div><div class=\"krow\"><span class=\"keycap \" data-key=\"Delete\" style=\"--s:4\">Del</span><span class=\"keycap \" data-key=\"End\" style=\"--s:4\">End</span><span class=\"keycap \" data-key=\"PgDn\" style=\"--s:4\">PgDn</span></div><div class=\"krow\"><span style=\"grid-column:span 12\"></span></div><div class=\"krow\"><span style=\"grid-column:span 4\"></span><span class=\"keycap \" data-key=\"↑\" style=\"--s:4\">↑</span><span style=\"grid-column:span 4\"></span></div><div class=\"krow\"><span class=\"keycap \" data-key=\"←\" style=\"--s:4\">←</span><span class=\"keycap \" data-key=\"↓\" style=\"--s:4\">↓</span><span class=\"keycap \" data-key=\"→\" style=\"--s:4\">→</span></div></div></div></div></div>","front":"<svg class=\"gamepad-svg ks-product-render\" viewBox=\"40 52 680 396\" role=\"img\" aria-label=\"手柄正面位置图（Xbox 类布局）\"><defs><linearGradient id=\"ks-f2-case\" x1=\"0.16\" y1=\"0\" x2=\"0.84\" y2=\"1\"><stop offset=\"0\" stop-color=\"#8b9bb0\"/><stop offset=\"0.16\" stop-color=\"#5a6b80\"/><stop offset=\"0.46\" stop-color=\"#334255\"/><stop offset=\"0.78\" stop-color=\"#202c3d\"/><stop offset=\"1\" stop-color=\"#131c29\"/></linearGradient><linearGradient id=\"ks-f2-lower\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#2b384a\"/><stop offset=\"0.6\" stop-color=\"#182231\"/><stop offset=\"1\" stop-color=\"#0a111c\"/></linearGradient><linearGradient id=\"ks-f2-grip\" x1=\"0.2\" y1=\"0\" x2=\"0.8\" y2=\"1\"><stop offset=\"0\" stop-color=\"#3e5066\"/><stop offset=\"0.45\" stop-color=\"#2b3a4e\"/><stop offset=\"1\" stop-color=\"#172332\"/></linearGradient><linearGradient id=\"ks-f2-sh\" x1=\"0\" y1=\"0\" x2=\"0.15\" y2=\"1\"><stop offset=\"0\" stop-color=\"#9cb0c4\"/><stop offset=\"0.24\" stop-color=\"#65788d\"/><stop offset=\"0.68\" stop-color=\"#334458\"/><stop offset=\"1\" stop-color=\"#202d3e\"/></linearGradient><linearGradient id=\"ks-f2-knob\" x1=\"0.25\" y1=\"0\" x2=\"0.75\" y2=\"1\"><stop offset=\"0\" stop-color=\"#6c8096\"/><stop offset=\"0.32\" stop-color=\"#45576c\"/><stop offset=\"0.75\" stop-color=\"#253447\"/><stop offset=\"1\" stop-color=\"#15202f\"/></linearGradient><linearGradient id=\"ks-f2-dish\" x1=\"0.2\" y1=\"0\" x2=\"0.8\" y2=\"1\"><stop offset=\"0\" stop-color=\"#1c293a\"/><stop offset=\"0.65\" stop-color=\"#2a3b4f\"/><stop offset=\"1\" stop-color=\"#3b4f66\"/></linearGradient><linearGradient id=\"ks-f2-key\" x1=\"0.3\" y1=\"0\" x2=\"0.7\" y2=\"1\"><stop offset=\"0\" stop-color=\"#6e8299\"/><stop offset=\"0.3\" stop-color=\"#46586e\"/><stop offset=\"0.75\" stop-color=\"#2b394c\"/><stop offset=\"1\" stop-color=\"#1c2737\"/></linearGradient><linearGradient id=\"ks-f2-rim\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"0.85\"><stop offset=\"0\" stop-color=\"#e3f3ff\" stop-opacity=\"0.78\"/><stop offset=\"0.35\" stop-color=\"#9ec3de\" stop-opacity=\"0.42\"/><stop offset=\"1\" stop-color=\"#5d7994\" stop-opacity=\"0.14\"/></linearGradient><radialGradient id=\"ks-f2-glow\" cx=\"0.5\" cy=\"0.18\" r=\"0.75\"><stop offset=\"0\" stop-color=\"#cce9fb\" stop-opacity=\"0.24\"/><stop offset=\"0.55\" stop-color=\"#7fa8c9\" stop-opacity=\"0.06\"/><stop offset=\"1\" stop-color=\"#091322\" stop-opacity=\"0.18\"/></radialGradient><radialGradient id=\"ks-f2-floor\" cx=\"0.5\" cy=\"0.5\" r=\"0.5\"><stop offset=\"0\" stop-color=\"#06101e\" stop-opacity=\"0.74\"/><stop offset=\"0.55\" stop-color=\"#061222\" stop-opacity=\"0.34\"/><stop offset=\"1\" stop-color=\"#061222\" stop-opacity=\"0\"/></radialGradient><pattern id=\"ks-f2-tex\" width=\"5\" height=\"5\" patternUnits=\"userSpaceOnUse\"><circle cx=\"1.25\" cy=\"1.25\" r=\"0.58\" fill=\"#c7d8e8\" opacity=\"0.34\"/><circle cx=\"3.75\" cy=\"3.75\" r=\"0.55\" fill=\"#101b29\" opacity=\"0.75\"/></pattern></defs><ellipse cx=\"380\" cy=\"414\" rx=\"306\" ry=\"26\" fill=\"url(#ks-f2-floor)\"/><g data-pad=\"LT\"><path d=\"M154 126 C152 93 173 72 205 70 L252 74 L258 109 C232 119 191 127 154 126 Z\" fill=\"#141f2d\" transform=\"translate(0 4)\"/><path d=\"M154 126 C152 93 173 72 205 70 L252 74 L258 109 C232 119 191 127 154 126 Z\" fill=\"url(#ks-f2-sh)\" class=\"pface\" stroke=\"#9fb4c8\" stroke-width=\"1.3\"/><text x=\"206\" y=\"88\" fill=\"#f3f8fd\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"12.5\" text-anchor=\"middle\" dominant-baseline=\"central\">LT</text></g><g data-pad=\"RT\"><path d=\"M606 126 C608 93 587 72 555 70 L508 74 L502 109 C528 119 569 127 606 126 Z\" fill=\"#141f2d\" transform=\"translate(0 4)\"/><path d=\"M606 126 C608 93 587 72 555 70 L508 74 L502 109 C528 119 569 127 606 126 Z\" fill=\"url(#ks-f2-sh)\" class=\"pface\" stroke=\"#9fb4c8\" stroke-width=\"1.3\"/><text x=\"554\" y=\"88\" fill=\"#f3f8fd\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"12.5\" text-anchor=\"middle\" dominant-baseline=\"central\">RT</text></g><path d=\"M158 119 C194 91 244 91 282 105 Q334 124 380 124 Q426 124 478 105 C516 91 566 91 602 119 C641 149 662 206 677 262 C690 310 698 364 674 392 C654 415 624 411 594 385 L530 328 C511 310 490 305 456 308 Q418 311 380 311 Q342 311 304 308 C270 305 249 310 230 328 L166 385 C136 411 106 415 86 392 C62 364 70 310 83 262 C98 206 119 149 158 119 Z\" fill=\"url(#ks-f2-lower)\" transform=\"translate(0 12) scale(1 1.015)\" stroke=\"#121b27\" stroke-width=\"2\"/><path d=\"M158 119 C194 91 244 91 282 105 Q334 124 380 124 Q426 124 478 105 C516 91 566 91 602 119 C641 149 662 206 677 262 C690 310 698 364 674 392 C654 415 624 411 594 385 L530 328 C511 310 490 305 456 308 Q418 311 380 311 Q342 311 304 308 C270 305 249 310 230 328 L166 385 C136 411 106 415 86 392 C62 364 70 310 83 262 C98 206 119 149 158 119 Z\" fill=\"url(#ks-f2-case)\" stroke=\"url(#ks-f2-rim)\" stroke-width=\"1.6\"/><path d=\"M158 119 C194 91 244 91 282 105 Q334 124 380 124 Q426 124 478 105 C516 91 566 91 602 119 C641 149 662 206 677 262 C690 310 698 364 674 392 C654 415 624 411 594 385 L530 328 C511 310 490 305 456 308 Q418 311 380 311 Q342 311 304 308 C270 305 249 310 230 328 L166 385 C136 411 106 415 86 392 C62 364 70 310 83 262 C98 206 119 149 158 119 Z\" fill=\"url(#ks-f2-glow)\"/><path d=\"M148 172 Q124 204 105 263 C86 322 80 368 96 386 C109 401 129 399 153 379 L216 324 Q231 309 245 303 C217 289 190 263 156 244 Q138 207 148 172 Z\" fill=\"url(#ks-f2-grip)\" stroke=\"#31445a\" stroke-width=\"0.9\"/><path d=\"M148 172 Q124 204 105 263 C86 322 80 368 96 386 C109 401 129 399 153 379 L216 324 Q231 309 245 303 C217 289 190 263 156 244 Q138 207 148 172 Z\" fill=\"url(#ks-f2-tex)\" opacity=\"0.42\"/><path d=\"M612 172 Q636 204 655 263 C674 322 680 368 664 386 C651 401 631 399 607 379 L544 324 Q529 309 515 303 C543 289 570 263 604 244 Q622 207 612 172 Z\" fill=\"url(#ks-f2-grip)\" stroke=\"#31445a\" stroke-width=\"0.9\"/><path d=\"M612 172 Q636 204 655 263 C674 322 680 368 664 386 C651 401 631 399 607 379 L544 324 Q529 309 515 303 C543 289 570 263 604 244 Q622 207 612 172 Z\" fill=\"url(#ks-f2-tex)\" opacity=\"0.42\"/><g data-pad=\"LB\"><path d=\"M139 140 C150 111 182 101 220 101 C242 101 259 105 270 110 L257 132 C233 128 201 132 163 148 Z\" fill=\"#15202e\" transform=\"translate(0 4)\"/><path d=\"M139 140 C150 111 182 101 220 101 C242 101 259 105 270 110 L257 132 C233 128 201 132 163 148 Z\" fill=\"url(#ks-f2-sh)\" class=\"pface\" stroke=\"#a4b8cc\" stroke-width=\"1.3\"/><text x=\"206\" y=\"117\" fill=\"#f3f8fd\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"13.5\" text-anchor=\"middle\" dominant-baseline=\"central\">LB</text></g><g data-pad=\"RB\"><path d=\"M621 140 C610 111 578 101 540 101 C518 101 501 105 490 110 L503 132 C527 128 559 132 597 148 Z\" fill=\"#15202e\" transform=\"translate(0 4)\"/><path d=\"M621 140 C610 111 578 101 540 101 C518 101 501 105 490 110 L503 132 C527 128 559 132 597 148 Z\" fill=\"url(#ks-f2-sh)\" class=\"pface\" stroke=\"#a4b8cc\" stroke-width=\"1.3\"/><text x=\"554\" y=\"117\" fill=\"#f3f8fd\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"13.5\" text-anchor=\"middle\" dominant-baseline=\"central\">RB</text></g><path d=\"M160 150 Q218 124 282 136 Q380 158 478 136 Q542 124 600 150\" fill=\"none\" stroke=\"#d8ecfa\" opacity=\"0.34\" stroke-width=\"1.7\" stroke-linecap=\"round\"/><path d=\"M250 301 Q315 289 380 292 Q445 289 510 301\" fill=\"none\" stroke=\"#c8dcf0\" opacity=\"0.16\" stroke-width=\"1.4\" stroke-linecap=\"round\"/><g data-pad=\"L3\"><circle cx=\"220\" cy=\"202\" r=\"40\" fill=\"#141e2c\" stroke=\"#7d92a8\" stroke-width=\"1\"/><circle cx=\"220\" cy=\"202\" r=\"35\" fill=\"#0e1622\" stroke=\"#3c5066\" stroke-width=\"1\"/><circle cx=\"220\" cy=\"202\" r=\"30\" class=\"pface\" fill=\"url(#ks-f2-knob)\" stroke=\"#a6bbd0\" stroke-width=\"1.2\"/><circle cx=\"220\" cy=\"202\" r=\"24\" fill=\"url(#ks-f2-tex)\" opacity=\"0.72\"/><circle cx=\"220\" cy=\"202\" r=\"18\" fill=\"url(#ks-f2-dish)\" stroke=\"#7c93aa\" stroke-opacity=\"0.45\" stroke-width=\"0.9\"/><path d=\"M220 174 v4 M220 226 v4 M192 202 h4 M244 202 h4\" stroke=\"#bfd5e8\" stroke-opacity=\"0.5\" stroke-width=\"1.5\" stroke-linecap=\"round\"/><text x=\"220\" y=\"202\" fill=\"#bdd4e8\" fill-opacity=\"0.62\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"700\" font-size=\"9.5\" text-anchor=\"middle\" dominant-baseline=\"central\">LS</text></g><g class=\"ks-stick-dir\" data-pad=\"LS_UP\"><circle cx=\"220\" cy=\"158\" r=\"11.5\" class=\"pface\"/><path class=\"ks-stick-arrow\" d=\"M220 153 l-4.5 6.5 h9 Z\" fill=\"currentColor\"/><text class=\"ks-stick-tag\" data-pad-tag=\"LS_UP\" x=\"220\" y=\"158\"></text></g><g class=\"ks-stick-dir\" data-pad=\"LS_DOWN\"><circle cx=\"220\" cy=\"246\" r=\"11.5\" class=\"pface\"/><path class=\"ks-stick-arrow\" d=\"M220 251 l-4.5 -6.5 h9 Z\" fill=\"currentColor\"/><text class=\"ks-stick-tag\" data-pad-tag=\"LS_DOWN\" x=\"220\" y=\"246\"></text></g><g class=\"ks-stick-dir\" data-pad=\"LS_LEFT\"><circle cx=\"176\" cy=\"202\" r=\"11.5\" class=\"pface\"/><path class=\"ks-stick-arrow\" d=\"M171 202 l6.5 -4.5 v9 Z\" fill=\"currentColor\"/><text class=\"ks-stick-tag\" data-pad-tag=\"LS_LEFT\" x=\"176\" y=\"202\"></text></g><g class=\"ks-stick-dir\" data-pad=\"LS_RIGHT\"><circle cx=\"264\" cy=\"202\" r=\"11.5\" class=\"pface\"/><path class=\"ks-stick-arrow\" d=\"M269 202 l-6.5 -4.5 v9 Z\" fill=\"currentColor\"/><text class=\"ks-stick-tag\" data-pad-tag=\"LS_RIGHT\" x=\"264\" y=\"202\"></text></g><g data-pad=\"R3\"><circle cx=\"466\" cy=\"256\" r=\"38.5\" fill=\"#141e2c\" stroke=\"#7d92a8\" stroke-width=\"1\"/><circle cx=\"466\" cy=\"256\" r=\"33.5\" fill=\"#0e1622\" stroke=\"#3c5066\" stroke-width=\"1\"/><circle cx=\"466\" cy=\"256\" r=\"28.5\" class=\"pface\" fill=\"url(#ks-f2-knob)\" stroke=\"#a6bbd0\" stroke-width=\"1.2\"/><circle cx=\"466\" cy=\"256\" r=\"22.5\" fill=\"url(#ks-f2-tex)\" opacity=\"0.72\"/><circle cx=\"466\" cy=\"256\" r=\"17\" fill=\"url(#ks-f2-dish)\" stroke=\"#7c93aa\" stroke-opacity=\"0.45\" stroke-width=\"0.9\"/><path d=\"M466 229.5 v4 M466 278.5 v4 M439.5 256 h4 M488.5 256 h4\" stroke=\"#bfd5e8\" stroke-opacity=\"0.5\" stroke-width=\"1.5\" stroke-linecap=\"round\"/><text x=\"466\" y=\"256\" fill=\"#bdd4e8\" fill-opacity=\"0.62\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"700\" font-size=\"9.5\" text-anchor=\"middle\" dominant-baseline=\"central\">RS</text></g><g class=\"ks-stick-dir\" data-pad=\"RS_UP\"><circle cx=\"466\" cy=\"213\" r=\"11\" class=\"pface\"/><path class=\"ks-stick-arrow\" d=\"M466 208.5 l-4.2 6 h8.4 Z\" fill=\"currentColor\"/><text class=\"ks-stick-tag\" data-pad-tag=\"RS_UP\" x=\"466\" y=\"213\"></text></g><g class=\"ks-stick-dir\" data-pad=\"RS_DOWN\"><circle cx=\"466\" cy=\"299\" r=\"11\" class=\"pface\"/><path class=\"ks-stick-arrow\" d=\"M466 303.5 l-4.2 -6 h8.4 Z\" fill=\"currentColor\"/><text class=\"ks-stick-tag\" data-pad-tag=\"RS_DOWN\" x=\"466\" y=\"299\"></text></g><g class=\"ks-stick-dir\" data-pad=\"RS_LEFT\"><circle cx=\"423\" cy=\"256\" r=\"11\" class=\"pface\"/><path class=\"ks-stick-arrow\" d=\"M418.5 256 l6 -4.2 v8.4 Z\" fill=\"currentColor\"/><text class=\"ks-stick-tag\" data-pad-tag=\"RS_LEFT\" x=\"423\" y=\"256\"></text></g><g class=\"ks-stick-dir\" data-pad=\"RS_RIGHT\"><circle cx=\"509\" cy=\"256\" r=\"11\" class=\"pface\"/><path class=\"ks-stick-arrow\" d=\"M513.5 256 l-6 -4.2 v8.4 Z\" fill=\"currentColor\"/><text class=\"ks-stick-tag\" data-pad-tag=\"RS_RIGHT\" x=\"509\" y=\"256\"></text></g><g data-pad=\"DPAD\"><circle cx=\"298\" cy=\"256\" r=\"41\" fill=\"#152030\" stroke=\"#6c8299\" stroke-width=\"1.1\"/><circle cx=\"298\" cy=\"256\" r=\"37\" fill=\"url(#ks-f2-dish)\" stroke=\"#2c3e52\" stroke-width=\"0.9\"/><path d=\"M288 224 Q288 221 291 221 H305 Q308 221 308 224 V246 H330 Q333 246 333 249 V263 Q333 266 330 266 H308 V288 Q308 291 305 291 H291 Q288 291 288 288 V266 H266 Q263 266 263 263 V249 Q263 246 266 246 H288 Z\" fill=\"url(#ks-f2-key)\" class=\"pface\" stroke=\"#a6b9cc\" stroke-width=\"1.25\" stroke-linejoin=\"round\"/><circle cx=\"298\" cy=\"256\" r=\"6.5\" fill=\"#233244\" stroke=\"#6e849b\" stroke-opacity=\"0.45\" stroke-width=\"0.8\"/><g class=\"ks-dpad-dir\" data-pad=\"DPAD_UP\"><rect x=\"286\" y=\"220\" width=\"24\" height=\"26\" rx=\"4\" class=\"pface\"/><path d=\"M298 227 l-4.2 6 h8.4 Z\" fill=\"#dcebf7\"/></g><g class=\"ks-dpad-dir\" data-pad=\"DPAD_DOWN\"><rect x=\"286\" y=\"266\" width=\"24\" height=\"26\" rx=\"4\" class=\"pface\"/><path d=\"M298 285 l-4.2 -6 h8.4 Z\" fill=\"#dcebf7\"/></g><g class=\"ks-dpad-dir\" data-pad=\"DPAD_LEFT\"><rect x=\"262\" y=\"244\" width=\"26\" height=\"24\" rx=\"4\" class=\"pface\"/><path d=\"M269 256 l6 -4.2 v8.4 Z\" fill=\"#dcebf7\"/></g><g class=\"ks-dpad-dir\" data-pad=\"DPAD_RIGHT\"><rect x=\"308\" y=\"244\" width=\"26\" height=\"24\" rx=\"4\" class=\"pface\"/><path d=\"M327 256 l-6 -4.2 v8.4 Z\" fill=\"#dcebf7\"/></g></g><g data-pad=\"Y\"><circle cx=\"540\" cy=\"170\" r=\"20.2\" fill=\"#152030\" stroke=\"#6b8197\" stroke-width=\"0.8\"/><circle cx=\"540\" cy=\"170\" r=\"16.5\" class=\"pface\" fill=\"url(#ks-f2-key)\" stroke=\"#b3c7da\" stroke-opacity=\"0.72\" stroke-width=\"1.15\"/><circle cx=\"540\" cy=\"170\" r=\"13.6\" fill=\"none\" stroke=\"#f5d76e\" stroke-opacity=\"0.48\" stroke-width=\"1\"/><text x=\"540\" y=\"170\" fill=\"#ffe380\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"16\" text-anchor=\"middle\" dominant-baseline=\"central\">Y</text></g><g data-pad=\"B\"><circle cx=\"570\" cy=\"200\" r=\"20.2\" fill=\"#152030\" stroke=\"#6b8197\" stroke-width=\"0.8\"/><circle cx=\"570\" cy=\"200\" r=\"16.5\" class=\"pface\" fill=\"url(#ks-f2-key)\" stroke=\"#b3c7da\" stroke-opacity=\"0.72\" stroke-width=\"1.15\"/><circle cx=\"570\" cy=\"200\" r=\"13.6\" fill=\"none\" stroke=\"#ff8e85\" stroke-opacity=\"0.48\" stroke-width=\"1\"/><text x=\"570\" y=\"200\" fill=\"#ffa59e\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"16\" text-anchor=\"middle\" dominant-baseline=\"central\">B</text></g><g data-pad=\"A\"><circle cx=\"540\" cy=\"230\" r=\"20.2\" fill=\"#152030\" stroke=\"#6b8197\" stroke-width=\"0.8\"/><circle cx=\"540\" cy=\"230\" r=\"16.5\" class=\"pface\" fill=\"url(#ks-f2-key)\" stroke=\"#b3c7da\" stroke-opacity=\"0.72\" stroke-width=\"1.15\"/><circle cx=\"540\" cy=\"230\" r=\"13.6\" fill=\"none\" stroke=\"#7ee89d\" stroke-opacity=\"0.48\" stroke-width=\"1\"/><text x=\"540\" y=\"230\" fill=\"#9ef4b4\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"16\" text-anchor=\"middle\" dominant-baseline=\"central\">A</text></g><g data-pad=\"X\"><circle cx=\"510\" cy=\"200\" r=\"20.2\" fill=\"#152030\" stroke=\"#6b8197\" stroke-width=\"0.8\"/><circle cx=\"510\" cy=\"200\" r=\"16.5\" class=\"pface\" fill=\"url(#ks-f2-key)\" stroke=\"#b3c7da\" stroke-opacity=\"0.72\" stroke-width=\"1.15\"/><circle cx=\"510\" cy=\"200\" r=\"13.6\" fill=\"none\" stroke=\"#7cc9ff\" stroke-opacity=\"0.48\" stroke-width=\"1\"/><text x=\"510\" y=\"200\" fill=\"#9fdaff\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"16\" text-anchor=\"middle\" dominant-baseline=\"central\">X</text></g><g data-pad=\"GUIDE\"><circle cx=\"380\" cy=\"152\" r=\"16\" fill=\"#132030\" stroke=\"#93bad4\" stroke-width=\"1.15\"/><circle cx=\"380\" cy=\"152\" r=\"12.8\" class=\"pface\" fill=\"url(#ks-f2-key)\" stroke=\"#72d8f2\" stroke-opacity=\"0.55\" stroke-width=\"1\"/><path d=\"M373.6 155.8 L376.4 148.4 L380 152.8 L383.6 148.4 L386.4 155.8\" fill=\"none\" stroke=\"#d5f7ff\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/></g><g data-pad=\"BACK\"><rect x=\"309\" y=\"177\" width=\"50\" height=\"20\" rx=\"10\" fill=\"#142030\" stroke=\"#687e94\" stroke-width=\"0.9\"/><rect x=\"310\" y=\"178\" width=\"48\" height=\"18\" rx=\"9\" class=\"pface\" fill=\"url(#ks-f2-key)\" stroke=\"#92aac0\" stroke-width=\"1\"/><text x=\"334\" y=\"187\" fill=\"#edf6fc\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"9.6\" text-anchor=\"middle\" dominant-baseline=\"central\">BACK</text></g><g data-pad=\"START\"><rect x=\"401\" y=\"177\" width=\"50\" height=\"20\" rx=\"10\" fill=\"#142030\" stroke=\"#687e94\" stroke-width=\"0.9\"/><rect x=\"402\" y=\"178\" width=\"48\" height=\"18\" rx=\"9\" class=\"pface\" fill=\"url(#ks-f2-key)\" stroke=\"#92aac0\" stroke-width=\"1\"/><text x=\"426\" y=\"187\" fill=\"#edf6fc\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"9.6\" text-anchor=\"middle\" dominant-baseline=\"central\">START</text></g><rect x=\"369\" y=\"207\" width=\"22\" height=\"13\" rx=\"6.5\" fill=\"#182637\" stroke=\"#6d849a\" stroke-width=\"0.8\"/><circle cx=\"380\" cy=\"213.5\" r=\"2.6\" fill=\"#9fd7ed\" opacity=\"0.8\"/><text x=\"380\" y=\"271\" fill=\"#9eb4c8\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"10\" text-anchor=\"middle\" dominant-baseline=\"central\">M A X T O O L</text><rect x=\"366\" y=\"282\" width=\"28\" height=\"2.8\" rx=\"1.4\" fill=\"#82e5f7\" opacity=\"0.82\"/><g class=\"ks-btn-tags\" aria-hidden=\"true\"><text class=\"ks-btn-tag\" data-pad-tag=\"LT\" x=\"148\" y=\"84\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"RT\" x=\"612\" y=\"84\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"LB\" x=\"122\" y=\"128\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"RB\" x=\"638\" y=\"128\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"BACK\" x=\"334\" y=\"165\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"START\" x=\"426\" y=\"165\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"Y\" x=\"540\" y=\"143\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"B\" x=\"604\" y=\"200\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"A\" x=\"540\" y=\"257\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"X\" x=\"476\" y=\"182\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"DPAD_UP\" x=\"298\" y=\"212\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"DPAD_DOWN\" x=\"298\" y=\"304\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"DPAD_LEFT\" x=\"246\" y=\"275\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"DPAD_RIGHT\" x=\"347\" y=\"256\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"L3\" x=\"220\" y=\"221\"></text><text class=\"ks-btn-tag\" data-pad-tag=\"R3\" x=\"466\" y=\"274\"></text></g></svg>","rear":"<svg class=\"gamepad-svg ks-product-render\" viewBox=\"40 52 680 396\" role=\"img\" aria-label=\"手柄背面位置图（L4 和 R4）\"><defs><linearGradient id=\"ks-r2-case\" x1=\"0.16\" y1=\"0\" x2=\"0.84\" y2=\"1\"><stop offset=\"0\" stop-color=\"#7c8c9f\"/><stop offset=\"0.22\" stop-color=\"#516175\"/><stop offset=\"0.6\" stop-color=\"#2d3b4e\"/><stop offset=\"1\" stop-color=\"#151f2d\"/></linearGradient><linearGradient id=\"ks-r2-lower\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#2a3749\"/><stop offset=\"0.6\" stop-color=\"#172130\"/><stop offset=\"1\" stop-color=\"#0a111c\"/></linearGradient><linearGradient id=\"ks-r2-grip\" x1=\"0.2\" y1=\"0\" x2=\"0.8\" y2=\"1\"><stop offset=\"0\" stop-color=\"#3e5066\"/><stop offset=\"0.45\" stop-color=\"#29384c\"/><stop offset=\"1\" stop-color=\"#162231\"/></linearGradient><linearGradient id=\"ks-r2-paddle\" x1=\"0\" y1=\"0\" x2=\"0.85\" y2=\"1\"><stop offset=\"0\" stop-color=\"#879bb0\"/><stop offset=\"0.28\" stop-color=\"#576c82\"/><stop offset=\"0.72\" stop-color=\"#324559\"/><stop offset=\"1\" stop-color=\"#223244\"/></linearGradient><linearGradient id=\"ks-r2-rim\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"0.85\"><stop offset=\"0\" stop-color=\"#e0f1fd\" stop-opacity=\"0.7\"/><stop offset=\"0.4\" stop-color=\"#98bdd8\" stop-opacity=\"0.38\"/><stop offset=\"1\" stop-color=\"#5a7690\" stop-opacity=\"0.14\"/></linearGradient><radialGradient id=\"ks-r2-floor\" cx=\"0.5\" cy=\"0.5\" r=\"0.5\"><stop offset=\"0\" stop-color=\"#06101e\" stop-opacity=\"0.74\"/><stop offset=\"0.55\" stop-color=\"#061222\" stop-opacity=\"0.34\"/><stop offset=\"1\" stop-color=\"#061222\" stop-opacity=\"0\"/></radialGradient><pattern id=\"ks-r2-tex\" width=\"5\" height=\"5\" patternUnits=\"userSpaceOnUse\"><circle cx=\"1.25\" cy=\"1.25\" r=\"0.58\" fill=\"#c7d8e8\" opacity=\"0.34\"/><circle cx=\"3.75\" cy=\"3.75\" r=\"0.55\" fill=\"#101b29\" opacity=\"0.75\"/></pattern></defs><ellipse cx=\"380\" cy=\"414\" rx=\"306\" ry=\"26\" fill=\"url(#ks-r2-floor)\"/><path d=\"M158 122 C160 94 180 76 210 74 L254 78 L258 112 Z\" fill=\"#253446\" stroke=\"#7d93a8\" stroke-width=\"1.1\"/><path d=\"M602 122 C600 94 580 76 550 74 L506 78 L502 112 Z\" fill=\"#253446\" stroke=\"#7d93a8\" stroke-width=\"1.1\"/><path d=\"M152 124 C184 99 248 97 292 116 Q380 142 468 116 C512 97 576 99 608 124 C647 153 670 222 681 276 C692 324 696 371 671 393 C649 412 623 405 596 381 L520 315 Q496 297 454 301 Q380 307 306 301 Q264 297 240 315 L164 381 C137 405 111 412 89 393 C64 371 68 324 79 276 C90 222 113 153 152 124 Z\" fill=\"url(#ks-r2-lower)\" transform=\"translate(0 12) scale(1 1.015)\" stroke=\"#121b27\" stroke-width=\"2\"/><path d=\"M152 124 C184 99 248 97 292 116 Q380 142 468 116 C512 97 576 99 608 124 C647 153 670 222 681 276 C692 324 696 371 671 393 C649 412 623 405 596 381 L520 315 Q496 297 454 301 Q380 307 306 301 Q264 297 240 315 L164 381 C137 405 111 412 89 393 C64 371 68 324 79 276 C90 222 113 153 152 124 Z\" fill=\"url(#ks-r2-case)\" stroke=\"url(#ks-r2-rim)\" stroke-width=\"1.5\"/><path d=\"M148 190 C114 221 94 285 87 330 C81 364 86 386 104 393 C122 401 141 392 159 376 L225 320 Q238 310 258 301 Q224 283 203 255 Q185 224 148 190 Z\" fill=\"url(#ks-r2-grip)\" stroke=\"#31445a\" stroke-width=\"0.9\"/><path d=\"M148 190 C114 221 94 285 87 330 C81 364 86 386 104 393 C122 401 141 392 159 376 L225 320 Q238 310 258 301 Q224 283 203 255 Q185 224 148 190 Z\" fill=\"url(#ks-r2-tex)\" opacity=\"0.44\"/><path d=\"M612 190 C646 221 666 285 673 330 C679 364 674 386 656 393 C638 401 619 392 601 376 L535 320 Q522 310 502 301 Q536 283 557 255 Q575 224 612 190 Z\" fill=\"url(#ks-r2-grip)\" stroke=\"#31445a\" stroke-width=\"0.9\"/><path d=\"M612 190 C646 221 666 285 673 330 C679 364 674 386 656 393 C638 401 619 392 601 376 L535 320 Q522 310 502 301 Q536 283 557 255 Q575 224 612 190 Z\" fill=\"url(#ks-r2-tex)\" opacity=\"0.44\"/><rect x=\"364\" y=\"121\" width=\"32\" height=\"9\" rx=\"4.5\" fill=\"#0d1520\" stroke=\"#6d869e\" stroke-width=\"1\"/><path d=\"M148 151 Q212 105 298 130 Q380 152 462 130 Q548 105 612 151\" fill=\"none\" stroke=\"#d0e5f5\" opacity=\"0.36\" stroke-width=\"1.8\" stroke-linecap=\"round\"/><path d=\"M298 160 Q380 154 462 160 L482 246 Q481 261 463 267 L297 267 Q279 261 278 246 Z\" fill=\"#223244\" stroke=\"#8ea6bd\" stroke-opacity=\"0.38\" stroke-width=\"1.1\"/><path d=\"M312 170 Q380 166 448 170\" fill=\"none\" stroke=\"#b6cde0\" opacity=\"0.28\" stroke-width=\"1.4\" stroke-linecap=\"round\"/><rect x=\"332\" y=\"221\" width=\"96\" height=\"24\" rx=\"7\" fill=\"#15202e\" stroke=\"#5b7288\" stroke-width=\"0.9\"/><text x=\"380\" y=\"233\" fill=\"#a5bbd0\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"9.5\" text-anchor=\"middle\" dominant-baseline=\"central\">M A X T O O L</text><g data-pad=\"L4\"><path d=\"M201 193 C201 184 211 179 224 181 L257 189 C265 191 269 199 266 208 L255 238 C251 246 242 249 232 246 L205 235 C198 231 196 223 198 213 Z\" fill=\"#111d2b\" transform=\"translate(0 5)\"/><path d=\"M201 193 C201 184 211 179 224 181 L257 189 C265 191 269 199 266 208 L255 238 C251 246 242 249 232 246 L205 235 C198 231 196 223 198 213 Z\" fill=\"url(#ks-r2-paddle)\" class=\"pface\" stroke=\"#aec4d8\" stroke-width=\"1.3\"/><circle cx=\"211\" cy=\"204\" r=\"1.7\" fill=\"#d3e6f7\" opacity=\"0.55\"/><circle cx=\"209\" cy=\"214\" r=\"1.7\" fill=\"#d3e6f7\" opacity=\"0.55\"/><circle cx=\"211\" cy=\"224\" r=\"1.7\" fill=\"#d3e6f7\" opacity=\"0.55\"/><text x=\"235\" y=\"214\" fill=\"#f0f8ff\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"15.5\" text-anchor=\"middle\" dominant-baseline=\"central\">L4</text></g><g data-pad=\"R4\"><path d=\"M559 193 C559 184 549 179 536 181 L503 189 C495 191 491 199 494 208 L505 238 C509 246 518 249 528 246 L555 235 C562 231 564 223 562 213 Z\" fill=\"#111d2b\" transform=\"translate(0 5)\"/><path d=\"M559 193 C559 184 549 179 536 181 L503 189 C495 191 491 199 494 208 L505 238 C509 246 518 249 528 246 L555 235 C562 231 564 223 562 213 Z\" fill=\"url(#ks-r2-paddle)\" class=\"pface\" stroke=\"#aec4d8\" stroke-width=\"1.3\"/><circle cx=\"549\" cy=\"204\" r=\"1.7\" fill=\"#d3e6f7\" opacity=\"0.55\"/><circle cx=\"551\" cy=\"214\" r=\"1.7\" fill=\"#d3e6f7\" opacity=\"0.55\"/><circle cx=\"549\" cy=\"224\" r=\"1.7\" fill=\"#d3e6f7\" opacity=\"0.55\"/><text x=\"525\" y=\"214\" fill=\"#f0f8ff\" font-family=\"Segoe UI, system-ui, sans-serif\" font-weight=\"750\" font-size=\"15.5\" text-anchor=\"middle\" dominant-baseline=\"central\">R4</text></g></svg>"};
  const pick = { keys: "", pads: "", side: "front", tab: { keys: "hotkeys", pads: "hotkeys" } };
  const t = value => window.HD_I18N?.tr(value) || value;
  const esc = value => String(value ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
  const glyphs = {
    console:'<rect x="3" y="4" width="18" height="13" rx="2"/><path d="M8 21h8m-4-4v4"/>',
    qam:'<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M15 4v16m2-10h2m-2 4h2"/>',
    osd:'<path d="M1 13h6l3-7 4 13 3-8h6"/>',
    monitor:'<rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8m-4-4v4"/>',
    insert:'<path d="M4 10V6a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v4m-16 4v4a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-4M8 12h8m-4-4v8"/>',
    tdpUp:'<path d="M13 2 5 13h6l-1 9 9-12h-6z"/>',
    tdpDown:'<path d="M13 2 5 13h6l-1 9 9-12h-6z"/>',
    rsr:'<path d="M8 3H3v5m13-5h5v5m-5 13h5v-5M8 21H3v-5m5 0 8-8"/>',
    screenshot:'<rect x="3" y="6" width="18" height="14" rx="3"/><circle cx="12" cy="13" r="3"/><path d="m8 6 1-3h6l1 3"/>',
    launchApp:'<rect x="3" y="6" width="18" height="15" rx="2"/><path d="M3 10h18m-12 6h6m-3-3 3 3-3 3"/>',
    more:'<rect x="3" y="4" width="18" height="16" rx="3"/><path d="M8 8h8m-8 4h8m-8 4h4"/>',
    key:'<rect x="2" y="5" width="20" height="14" rx="3"/><path d="M6 9h1m3 0h1m3 0h1m3 0h1M6 13h1m3 0h1m3 0h1m3 0h1m-10 3h6"/>',
    pad:'<path d="M8 8h8a5 5 0 0 1 4 4l1 4c.4 2-1.4 3-3 2l-3-2H9l-3 2c-1.6 1-3.4 0-3-2l1-4a5 5 0 0 1 4-4zM8 11v4m-2-2h4m5 0h1m2-2h1"/>',
    chevron:'<path d="m9 6 6 6-6 6"/>'
  };
  const vkLabels = {
    8:"Backspace", 9:"Tab", 13:"Enter", 19:"Pause", 20:"CapsLock", 27:"Esc", 32:"Space",
    33:"PgUp", 34:"PgDn", 35:"End", 36:"Home", 37:"←", 38:"↑", 39:"→", 40:"↓",
    44:"PrtSc", 45:"Insert", 46:"Delete", 91:"Win", 92:"Win", 93:"Menu", 145:"ScrLk",
    186:";", 187:"=", 188:",", 189:"−", 190:".", 191:"/", 192:"\x60", 219:"[", 220:"\\", 221:"]", 222:"'"
  };
  const numLabels = { 106:"小键盘 ×", 107:"小键盘 +", 109:"小键盘 −", 110:"小键盘 .", 111:"小键盘 ÷", 144:"NumLock" };
  const icons = name => '<svg class="ks-icon" viewBox="0 0 24 24" aria-hidden="true">' + (glyphs[name] || glyphs.key) + '</svg>';
  function keyboardCaps(binding) {
    const code = Number(binding?.virtualKey);
    if (!Number.isInteger(code) || code <= 0) return [];
    const mods = Number(binding.modifiers) || 0;
    const display = String(binding.displayText || "").trim();
    const finalText = display.split(/\s+\+\s+/).pop()?.trim() || "";
    const key = vkLabels[code] || numLabels[code]
      || (code >= 48 && code <= 57 || code >= 65 && code <= 90 ? String.fromCharCode(code) : "")
      || (code >= 96 && code <= 105 ? "小键盘 " + (code - 96) : "")
      || (code >= 112 && code <= 135 ? "F" + (code - 111) : "")
      || finalText || ("VK " + code);
    return [mods & 2 && "Ctrl", mods & 1 && "Alt", mods & 4 && "Shift", mods & 8 && "Win", key].filter(Boolean);
  }
  const normalizePad = cap => {
    if (/^(?:UP|DOWN|LEFT|RIGHT|D[- _]?PAD.*|D[- _]?(?:UP|DOWN|LEFT|RIGHT))$/.test(cap)) return "DPAD";
    if (["LS", "LEFTTHUMB"].includes(cap)) return "L3";
    if (["RS", "RIGHTTHUMB"].includes(cap)) return "R3";
    if (cap === "VIEW") return "BACK";
    if (cap === "MENU") return "START";
    if (["MODE", "HOME", "XBOX", "F13", "MENU_KEY"].includes(cap)) return "GUIDE";
    return cap;
  };
  const capsHtml = (caps, pad) => {
    if (!caps.length) return '<span class="ks-empty">未绑定</span>';
    return caps.map(cap => '<kbd class="ks-cap' + (pad && /^[ABXY]$/.test(cap) ? ' ks-face ks-face-' + cap : pad && /^[LR][BT]$/.test(cap) ? ' ks-shoulder' : '') + '">' + esc(cap) + '</kbd>').join('<span class="ks-plus" aria-hidden="true">+</span>');
  };
  const label = row => !row.caps.length ? "未绑定" : row.enabled ? "已启用" : "已绑定 · 停用";

  function render(kind, available, options = {}) {
    if (!available.length) return "";
    const pad = kind === "pads";
    const rows = available.map(row => ({ ...row, caps:pad ? (Array.isArray(row.buttons) ? row.buttons.map(x => String(x).toUpperCase()) : []) : keyboardCaps(row.bind) }));
    const chosen = rows.find(row => row.slot === pick[kind]) || rows.find(row => row.enabled && row.caps.length) || (pad ? rows.find(row => row.slot === "screenshot") : null) || rows[0];
    let face = !pad || pick.side !== "rear";
    const more = options.more ? '<button type="button" class="btn btn-sm ks-more" data-ks-jump="' + esc(options.more) + '" data-focusable="true">' + (pad ? '更多手柄设置' : '自定义快捷键') + icons("chevron") + '</button>' : "";
    const extraTabs = Array.isArray(options.tabs) && options.tabs.length
      ? options.tabs
      : (pad && options.rumble ? [{ id: "rumble", label: "震动", html: options.rumble, cls: "ks-rumble-pane" }] : []);
    const validTabIds = ["hotkeys", ...extraTabs.map(x => x.id)];
    const tabKey = pad ? "pads" : "keys";
    const activeTab = validTabIds.includes(pick.tab[tabKey]) ? pick.tab[tabKey] : "hotkeys";
    const hotkeysTabLabel = options.hotkeysLabel || (pad ? "快捷键" : "全局快捷键");
    const tabBarHtml = extraTabs.length
      ? '<div class="ks-tabs" role="tablist" aria-label="' + (pad ? '手柄功能分类' : '快捷键分类') + '">' +
        '<button type="button" class="ks-tab" role="tab" data-ks-tab="hotkeys" aria-selected="' + (activeTab === "hotkeys") + '" data-focusable="true">' + esc(t(hotkeysTabLabel)) + '</button>' +
        extraTabs.map(tab => '<button type="button" class="ks-tab" role="tab" data-ks-tab="' + esc(tab.id) + '" aria-selected="' + (activeTab === tab.id) + '" data-focusable="true">' + esc(t(tab.label)) + '</button>').join("") +
        '</div>'
      : '';
    return '<section class="ks-studio' + (activeTab === "remap" ? ' ks-remap-active' : '') + '" data-ks-kind="' + kind + '">' +
      '<div class="ks-panel ks-device"><header class="ks-head"><div><span class="ks-kicker">' + (pad ? (activeTab === "remap" ? '手柄 · 按键转键鼠映射' : '手柄 · 快捷组合') : '键盘 · 全局按键') +
      '</span><h2>' + (pad ? '手柄位置图' : '键盘位置图') + '</h2></div>' +
      (pad ? '<div class="ks-sides" role="group" aria-label="手柄视图"><button type="button" class="btn btn-sm" data-ks-side="front" aria-pressed="' + face + '" data-focusable="true">正面</button><button type="button" class="btn btn-sm" data-ks-side="rear" aria-pressed="' + !face + '" data-focusable="true">背面</button></div>' : '<span class="ks-legend"><i></i> 当前组合</span>') +
      '</header><div class="ks-canvas"><div class="ks-plaque">' + (pad ? 'CONTROLLER' : 'KEYBOARD') + '<span>MAXTOOL</span></div>' +
      '<div data-ks-art="' + kind + '"></div>' +
      '<div class="ks-canvas-leg"><span data-ks-caption></span>' + (pad ? '<span>' + (activeTab === "remap" ? '直接点手柄按键或摇杆方向即可改键' : '示意布局，不代表连接状态') + '</span>' : '<span>修饰键统一在左侧标示</span>') + '</div></div>' +
      '<div class="ks-current" data-ks-hotkey-box' + (activeTab === "remap" ? ' hidden' : '') + ' aria-live="polite" aria-atomic="true"><div><span class="ks-kicker">当前选中</span><h3 data-ks-title></h3><span class="ks-note" data-ks-description></span></div><div class="ks-current-detail"><div class="ks-caps" data-ks-caps></div><span class="ks-status" data-ks-state></span></div></div>' +
      '<div class="ks-foot" data-ks-hotkey-foot' + (activeTab === "remap" ? ' hidden' : '') + '>' + rows.map(row => '<div class="ks-controls" data-ks-controls="' + esc(row.slot) + '"' + (row.slot === chosen.slot ? '' : ' hidden') + '>' + row.controls + '</div>').join("") + more + '</div>' +
      (pad && options.remapEditor ? '<div class="ks-remap-editor" data-ks-remap-editor' + (activeTab === "remap" ? '' : ' hidden') + '>' + options.remapEditor + '</div>' : '') +
      '</div>' +
      '<div class="ks-panel ks-mapping"><header class="ks-head"><div><span class="ks-kicker">' + (pad ? '分类设置' : '按键设置') + '</span><h2>' + (pad ? '手柄控制中心' : '按键绑定') + '</h2></div><span class="ks-count"><b>' + rows.filter(row => row.enabled && row.caps.length).length + ' ' + esc(t("已启用")) + '</b> / ' + rows.length + '</span></header>' +
      tabBarHtml +
      '<div class="ks-pane" data-ks-pane="hotkeys"' + (activeTab !== "hotkeys" ? ' hidden' : '') + '>' +
      '<div class="ks-list" role="group" aria-label="选一条查看按键位置">' + rows.map(row => '<button type="button" class="ks-row" data-focusable="true" data-ks-pick="' + esc(row.slot) + '" aria-pressed="' + (chosen.slot === row.slot) + '" data-ks-label="' + esc(row.label) + '" data-ks-keys="' + esc(JSON.stringify(row.caps)) + '" data-ks-note="' + esc(row.note || "") + '" data-ks-on="' + Boolean(row.enabled && row.caps.length) + '"><span class="ks-tile-icon">' + icons(row.slot) + '</span><span class="ks-row-title"><b>' + esc(row.label) + '</b><small class="' + (row.enabled && row.caps.length ? "ks-live" : "") + '">' + esc(label(row)) + '</small></span><span class="ks-row-end"><span class="ks-caps">' + capsHtml(row.caps, pad) + '</span><span class="ks-next">' + icons("chevron") + '</span></span></button>').join("") + '</div>' +
      (options.listFoot ? '<div class="ks-list-foot">' + options.listFoot + '</div>' : '') +
      (options.hotkeysExtra ? '<div class="ks-extra-stack">' + options.hotkeysExtra + '</div>' : '') +
      (pad ? '<aside class="ks-tip"><span class="ks-tile-icon">' + icons("pad") + '</span><div><b>录制手柄快捷键</b><small>支持单键或组合键，按下后松开即可录制。背键位置可切到背面查看。</small></div></aside>' : '') +
      '<div class="ks-list-hint">选一项看组合；点「录制」才会更改绑定。</div></div>' +
      extraTabs.map(tab => '<div class="ks-pane ' + esc(tab.cls || 'ks-tab-pane') + '" data-ks-pane="' + esc(tab.id) + '"' + (activeTab === tab.id ? '' : ' hidden') + '>' + tab.html + '</div>').join("") +
      '</div></section>';
  }

  function wire(root, priorGraph) {
    if (!root || root.dataset.ksReady === "true") return;
    const pad = root.dataset.ksKind === "pads";
    root.dataset.ksReady = "true";
    const get = selector => root.querySelector(selector);
    const graph = get("[data-ks-art]");
    if (graph && priorGraph?.dataset.ksArt === root.dataset.ksKind) {
      graph.replaceWith(priorGraph);
    } else if (graph) {
      graph.innerHTML = pad ? '<div class="ks-face-art"></div><div class="ks-rear-art" hidden></div>' : art.keyboard;
    }
    const rows = [...root.querySelectorAll("[data-ks-pick]")];
    const group = [...root.querySelectorAll("[data-ks-controls]")];
    let keyNodes = pad ? [] : [...root.querySelectorAll("[data-key]")];
    function isRemapMode() {
      return pad && pick.tab.pads === "remap";
    }
    function sync(row) {
      if (!row) return;
      if (isRemapMode()) return;
      for (const b of rows) b.setAttribute("aria-pressed", String(b === row));
      for (const c of group) c.hidden = c.dataset.ksControls !== row.dataset.ksPick;
      const caps = JSON.parse(row.dataset.ksKeys);
      const matched = new Set();
      for (const node of keyNodes) {
        const hit = caps.filter(cap => pad ? normalizePad(cap) === node.dataset.pad : cap === node.dataset.key);
        node.classList.toggle("hot", hit.length !== 0);
        for (const cap of hit) matched.add(cap);
      }
      const enabled = row.dataset.ksOn === "true";
      const missing = caps.filter(cap => !matched.has(cap));
      get("[data-ks-title]").textContent = t(row.dataset.ksLabel);
      get("[data-ks-description]").textContent = t(row.dataset.ksNote || (enabled ? "同时按下高亮按键即可触发" : caps.length ? "这组键已保存，启用后才会触发" : "录制一组按键后才能触发"));
      get("[data-ks-caps]").innerHTML = capsHtml(caps, pad);
      const status = get("[data-ks-state]");
      status.textContent = t(enabled ? "已启用" : caps.length ? "已停用" : "未绑定");
      status.classList.toggle("ks-live", enabled);
      get("[data-ks-caption]").textContent = pad && pick.side === "rear" ? t("背键可在右侧「背键」分页直接设置") : missing.length ? t("此布局未画出：") + missing.join("、") : t(caps.length ? "高亮键对应当前选择" : "当前没有绑定");
    }
    function setSide(side) {
      if (!pad) return;
      pick.side = side;
      const face = side !== "rear";
      const graph = get("[data-ks-art]");
      const front = get(".ks-face-art"), rear = get(".ks-rear-art");
      if (graph.dataset.ksArtSide !== side) {
        (face ? rear : front).replaceChildren();
        (face ? front : rear).innerHTML = face ? art.front : art.rear;
        graph.dataset.ksArtSide = side;
      }
      front.hidden = !face;
      rear.hidden = face;
      keyNodes = [...root.querySelectorAll("[data-pad]")];
      for (const btn of root.querySelectorAll("[data-ks-side]")) btn.setAttribute("aria-pressed", String(btn.dataset.ksSide === side));
    }
    root.addEventListener("click", e => {
      const target = e.target.closest("button");
      if (!target) {
        if (isRemapMode()) {
          const padEl = e.target.closest("[data-pad]");
          if (padEl && padEl.dataset.pad && padEl.dataset.pad !== "DPAD" && padEl.dataset.pad !== "GUIDE") {
            root.dispatchEvent(new CustomEvent("ks-pad-click", { bubbles: true, detail: { padId: padEl.dataset.pad } }));
          }
        }
        return;
      }
      if (target.dataset.ksPick) {
        pick[root.dataset.ksKind] = target.dataset.ksPick;
        if (pad) setSide("front");
        sync(target);
      } else if (target.dataset.ksTab) {
        const tabKey = root.dataset.ksKind === "pads" ? "pads" : "keys";
        pick.tab[tabKey] = target.dataset.ksTab;
        const remapOn = pad && pick.tab.pads === "remap";
        root.classList.toggle("ks-remap-active", remapOn);
        for (const btn of root.querySelectorAll("[data-ks-tab]")) btn.setAttribute("aria-selected", String(btn.dataset.ksTab === pick.tab[tabKey]));
        for (const pane of root.querySelectorAll("[data-ks-pane]")) pane.hidden = pane.dataset.ksPane !== pick.tab[tabKey];
        const hkBox = get("[data-ks-hotkey-box]"), hkFoot = get("[data-ks-hotkey-foot]"), rmEd = get("[data-ks-remap-editor]");
        if (hkBox) hkBox.hidden = remapOn;
        if (hkFoot) hkFoot.hidden = remapOn;
        if (rmEd) rmEd.hidden = !remapOn;
        if (remapOn) {
          root.dispatchEvent(new CustomEvent("ks-remap-shown", { bubbles: true }));
        } else {
          sync(rows.find(b => b.getAttribute("aria-pressed") === "true"));
        }
      } else if (target.dataset.ksSide) {
        setSide(target.dataset.ksSide);
        if (isRemapMode()) {
          root.dispatchEvent(new CustomEvent("ks-remap-shown", { bubbles: true }));
        } else {
          sync(rows.find(b => b.getAttribute("aria-pressed") === "true"));
        }
      } else if (target.dataset.ksJump) {
        const section = document.getElementById(target.dataset.ksJump);
        section?.scrollIntoView({ block:"start" });
        section?.querySelector("button:not(:disabled), input:not(:disabled)")?.focus({ preventScroll:true });
      }
    });
    root.addEventListener("dblclick", e => {
      if (!isRemapMode()) return;
      const padEl = e.target.closest("[data-pad]");
      if (padEl && padEl.dataset.pad && padEl.dataset.pad !== "DPAD" && padEl.dataset.pad !== "GUIDE") {
        e.preventDefault();
        root.dispatchEvent(new CustomEvent("ks-pad-dblclick", { bubbles: true, detail: { padId: padEl.dataset.pad } }));
      }
    });
    const origCountHtml = get(".ks-mapping .ks-count")?.innerHTML || "";
    root.dataset.ksOrigCount = origCountHtml;
    setSide(pick.side);
    if (isRemapMode()) {
      root.classList.add("ks-remap-active");
    } else {
      sync(rows.find(b => b.getAttribute("aria-pressed") === "true"));
    }
  }
  function shortRemapLabel(raw) {
    const s = String(raw || "").trim().toUpperCase();
    if (!s) return "";
    const m = { "MOUSE:LEFT": "左键", "MOUSE:RIGHT": "右键", "MOUSE:MIDDLE": "中键", "MOUSE:X1": "侧1", "MOUSE:X2": "侧2", "MOUSE:WHEEL_UP": "滚↑", "MOUSE:WHEEL_DOWN": "滚↓" };
    if (m[s]) return m[s];
    if (s.startsWith("KEY:")) {
      const k = s.slice(4);
      const km = { UP: "↑", DOWN: "↓", LEFT: "←", RIGHT: "→", SPACE: "Spc", ESC: "Esc", ENTER: "Ent", TAB: "Tab", SHIFT: "Shf", LSHIFT: "Shf", RSHIFT: "RSh", CTRL: "Ctl", LCTRL: "Ctl", RCTRL: "RCt", ALT: "Alt", LALT: "Alt", RALT: "RAl", BACKSPACE: "Bk", CAPSLOCK: "Cap", INSERT: "Ins", DELETE: "Del", PGUP: "PU", PGDN: "PD" };
      return (km[k] || k).slice(0, 4);
    }
    return s.slice(0, 4);
  }
  function syncRemapVisuals(root, selectedId, bindings) {
    if (!root || root.dataset.ksKind !== "pads") return;
    const isRemap = root.classList.contains("ks-remap-active");
    const countEl = root.querySelector(".ks-mapping .ks-count");
    const kickerEl = root.querySelector(".ks-device .ks-head .ks-kicker");
    if (!isRemap) {
      if (countEl && root.dataset.ksOrigCount) countEl.innerHTML = root.dataset.ksOrigCount;
      if (kickerEl) kickerEl.textContent = t("手柄 · 快捷组合");
      return;
    }
    const nodes = root.querySelectorAll("[data-pad]");
    for (const node of nodes) {
      const id = node.dataset.pad;
      if (!id || id === "DPAD" || id === "GUIDE") {
        node.classList.remove("hot", "mapped", "has-tag");
        continue;
      }
      const val = String(bindings?.[id] || "").trim();
      node.classList.toggle("hot", id === selectedId);
      node.classList.toggle("mapped", val.length > 0 && id !== selectedId);
      node.classList.toggle("has-tag", val.length > 0);
    }
    let mappedCount = 0;
    const allIds = ["LS_UP","LS_DOWN","LS_LEFT","LS_RIGHT","L3","RS_UP","RS_DOWN","RS_LEFT","RS_RIGHT","R3","DPAD_UP","DPAD_DOWN","DPAD_LEFT","DPAD_RIGHT","A","B","X","Y","LB","RB","LT","RT","BACK","START"];
    for (const id of allIds) {
      if (String(bindings?.[id] || "").trim().length > 0) mappedCount++;
    }
    for (const tag of root.querySelectorAll("[data-pad-tag]")) {
      const id = tag.dataset.padTag;
      const lbl = shortRemapLabel(bindings?.[id]);
      tag.textContent = lbl;
      tag.classList.toggle("is-hot", id === selectedId);
    }
    if (countEl) {
      countEl.innerHTML = "<b>" + t("已映射 ") + mappedCount + "</b> / 24";
    }
    if (kickerEl) {
      kickerEl.textContent = t("手柄 · 点击图案直接映射");
    }
    const cap = root.querySelector("[data-ks-caption]");
    if (cap) {
      cap.textContent = pick.side === "rear"
        ? t("点击 L4 / R4 可设置背面宏键")
        : t("单击选中改键 · 双击直接录制键盘 / 鼠标 / 滚轮");
    }
  }
  function setTab(tabId, kind = "pads") {
    if (typeof tabId === "string" && tabId) pick.tab[kind === "keys" ? "keys" : "pads"] = tabId;
  }
  window.MaxToolKeymapStudio = { render, wire, setTab, syncRemapVisuals, getPadSvg: () => art.front, getRearPadSvg: () => art.rear, getTab: (kind = "pads") => pick.tab[kind === "keys" ? "keys" : "pads"], keyboardCapHtml: binding => capsHtml(keyboardCaps(binding), false) };
})();
