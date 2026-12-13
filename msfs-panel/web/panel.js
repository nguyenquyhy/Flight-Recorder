/*
 * The Flight Recorder panel, shared by the MSFS toolbar window and the page Flight Recorder
 * serves to a desktop browser. It only shows what the application says and sends it commands.
 * Written without recent JavaScript: the simulator's embedded browser is old.
 */
var FlightRecorderPanel = (function () {
    var BASE_URL = 'http://127.0.0.1:39127';
    var POLL_MS = 400;
    var RATES = [0.25, 0.5, 0.75, 1, 1.5, 2, 3, 4, 8, 16];

    var IDLE = ['IdleEmpty', 'IdleSaved', 'IdleUnsaved'];
    var REPLAYING = ['ReplayingSaved', 'ReplayingUnsaved'];
    var PAUSED = ['PausingSaved', 'PausingUnsaved'];
    var SEEKABLE = ['DisconnectedSaved', 'DisconnectedUnsaved', 'IdleSaved', 'IdleUnsaved'].concat(PAUSED);
    var LABELS = {
        Start: 'Starting', DisconnectedEmpty: 'Not connected to the sim', DisconnectedSaved: 'Not connected to the sim',
        DisconnectedUnsaved: 'Not connected to the sim', IdleEmpty: 'Ready', IdleSaved: 'Ready',
        IdleUnsaved: 'Ready - not saved', SavingDisconnected: 'Saving...', SavingIdle: 'Saving...',
        LoadingDisconnected: 'Loading...', LoadingIdle: 'Loading...', Recording: 'Recording',
        ReplayingSaved: 'Replaying', ReplayingUnsaved: 'Replaying', PausingSaved: 'Paused', PausingUnsaved: 'Paused',
        End: 'Closed'
    };

    function request(method, path, body, done) {
        var xhr = new XMLHttpRequest();
        xhr.open(method, BASE_URL + path, true);
        xhr.setRequestHeader('X-FlightRecorder', '1');
        xhr.timeout = 5000;
        xhr.onload = function () {
            var result = null;
            if (xhr.status === 200) {
                try { result = JSON.parse(xhr.responseText); } catch (e) { result = null; }
            }
            done(result);
        };
        xhr.onerror = xhr.ontimeout = function () { done(null); };
        xhr.send(body ? JSON.stringify(body) : null);
    }

    function el(parent, tag, className, text) {
        var node = document.createElement(tag);
        if (className) { node.className = className; }
        if (text) { node.textContent = text; }
        parent.appendChild(node);
        return node;
    }

    function time(ms) {
        var seconds = Math.floor(ms / 1000);
        var rest = seconds % 60;
        return Math.floor(seconds / 60) + ':' + (rest < 10 ? '0' : '') + rest;
    }

    // The simulator's font has no tape-recorder symbols: they are drawn.
    var ICONS = {
        record: '<circle cx="12" cy="12" r="7" fill="#ff5c5c"/>',
        stop: '<rect x="6" y="6" width="12" height="12"/>',
        play: '<polygon points="7,4 20,12 7,20"/>',
        pause: '<rect x="6" y="5" width="4" height="14"/><rect x="14" y="5" width="4" height="14"/>',
        rewind: '<polygon points="12,5 2,12 12,19"/><polygon points="22,5 12,12 22,19"/>',
        forward: '<polygon points="2,5 12,12 2,19"/><polygon points="12,5 22,12 12,19"/>',
        start: '<rect x="4" y="5" width="3" height="14"/><polygon points="20,5 8,12 20,19"/>',
        end: '<polygon points="4,5 16,12 4,19"/><rect x="17" y="5" width="3" height="14"/>'
    };

    function mount(root) {
        var state = null;
        var stopped = false;
        var timer = null;
        var queue = [];
        var sending = false;
        var drag = null;

        root.innerHTML = '';
        root.className = 'fr-root';

        var status = el(root, 'div', 'fr-status', 'Connecting to Flight Recorder...');
        var info = el(root, 'div', 'fr-info');
        var message = el(root, 'div', 'fr-message fr-hidden');
        var body = el(root, 'div', 'fr-body');

        var buttons = [];
        function button(parent, text, states, onClick) {
            var node = el(parent, 'button', 'fr-btn', text);
            node.setAttribute('type', 'button');
            node.onclick = function () { if (!node.disabled) { onClick(); } };
            buttons.push({ node: node, states: states });
            return node;
        }
        function iconButton(parent, icon, title, states, onClick) {
            var node = button(parent, '', states, onClick);
            node.setAttribute('title', title);
            node.setAttribute('aria-label', title);
            node.innerHTML = '<svg viewBox="0 0 24 24" fill="#e8eef4">' + ICONS[icon] + '</svg>';
            return node;
        }
        function row() { return el(body, 'div', 'fr-row'); }

        // One command at a time, in the order they were pressed.
        function send(action, value, name, confirm) {
            var command = { action: action, value: value, name: name, confirm: !!confirm };
            var last = queue[queue.length - 1];
            if (action === 'seek' && last && last.action === 'seek') {
                queue[queue.length - 1] = command; // only the latest place of a drag matters
            } else {
                queue.push(command);
            }
            next();
        }

        function next() {
            if (sending || !queue.length) { return; }
            sending = true;
            var command = queue.shift();
            request('POST', '/api/command', command, function (result) {
                sending = false;
                if (!result) {
                    queue = [];
                    show('Flight Recorder does not answer.');
                } else if (result.confirmation) {
                    ask(result.confirmation, function () { send(command.action, command.value, command.name, true); });
                } else {
                    show(result.error || '');
                }
                if (queue.length) { next(); } else { refresh(); }
            });
        }
        function command(action, value) { return function () { send(action, value); }; }

        function show(text) {
            message.textContent = text;
            message.className = text ? 'fr-message' : 'fr-message fr-hidden';
        }

        var bar = el(body, 'div', 'fr-bar');
        var fill = el(bar, 'div', 'fr-fill');
        var knob = el(bar, 'div', 'fr-knob');
        var position = el(body, 'div', 'fr-position');

        function canSeek() { return !!state && state.durationMs > 0 && SEEKABLE.indexOf(state.state) >= 0; }

        function showPosition(fraction) {
            var duration = state ? state.durationMs : 0;
            fill.style.width = (100 * fraction) + '%';
            knob.style.left = (100 * fraction) + '%';
            position.textContent = state
                ? time(fraction * duration) + ' / ' + time(duration) + '   (' + state.frameCount + ' frames)'
                : '';
        }

        function moveDrag(event) {
            var box = bar.getBoundingClientRect();
            var fraction = Math.max(0, Math.min(1, (event.clientX - box.left) / box.width));
            if (fraction === drag.fraction) { return; }
            drag.fraction = fraction;
            showPosition(fraction);
            send('seek', fraction);
        }

        function endDrag() {
            if (!drag) { return; }
            drag = null;
            send('scrubEnd');
        }

        // The replay waits while the timeline is held, and goes on from where it is released.
        bar.onmousedown = function (event) {
            if (!canSeek()) { return; }
            event.preventDefault();
            event.stopPropagation();
            drag = { fraction: -1 };
            send('scrubStart');
            moveDrag(event);
        };
        function onMouseMove(event) { if (drag) { moveDrag(event); } }
        document.addEventListener('mousemove', onMouseMove);
        document.addEventListener('mouseup', endDrag);
        // A release outside the panel is never reported.
        root.onmouseleave = endDrag;

        var SEEKING = SEEKABLE.concat(REPLAYING);
        var STOPPABLE = ['Recording'].concat(REPLAYING, PAUSED);

        var deck = row();
        var rewind = iconButton(deck, 'rewind', 'Rewind', SEEKING, command('shuttle', -1));
        var play = iconButton(deck, 'play', 'Play', ['IdleSaved', 'IdleUnsaved'].concat(REPLAYING, PAUSED), command('play'));
        var pause = iconButton(deck, 'pause', 'Pause', REPLAYING.concat(PAUSED), command('pause'));
        var stop = iconButton(deck, 'stop', 'Stop', STOPPABLE, command('stop'));
        var forward = iconButton(deck, 'forward', 'Fast forward', SEEKING, command('shuttle', 1));
        deck.className += ' fr-deck';

        var second = row();
        var record = iconButton(second, 'record', 'Record', IDLE, command('record'));
        iconButton(second, 'start', 'Go to start', SEEKING, command('seek', 0));
        iconButton(second, 'end', 'Go to end', SEEKING, command('seek', 1));
        second.className += ' fr-deck';

        var skips = row();
        button(skips, '-60 s', SEEKING, command('skip', -60));
        button(skips, '-10 s', SEEKING, command('skip', -10));
        button(skips, '+10 s', SEEKING, command('skip', 10));
        button(skips, '+60 s', SEEKING, command('skip', 60));

        function changeRate(step) {
            return function () {
                var index = RATES.indexOf(parseFloat(String(state.rate).substring(1)));
                var next = RATES[Math.max(0, Math.min(RATES.length - 1, (index < 0 ? 3 : index) + step))];
                send('rate', next);
            };
        }
        var speed = row();
        button(speed, 'Slower', SEEKABLE.concat(REPLAYING), changeRate(-1));
        var rate = el(speed, 'div', 'fr-rate', 'x1');
        button(speed, 'Faster', SEEKABLE.concat(REPLAYING), changeRate(1));
        var repeat = button(speed, 'Repeat', null, function () { send('repeat', state.repeat ? 0 : 1); });

        var file = row();
        button(file, 'Trim start', SEEKABLE, command('trimStart'));
        button(file, 'Trim end', SEEKABLE, command('trimEnd'));
        button(file, 'Save', ['DisconnectedSaved', 'DisconnectedUnsaved', 'IdleSaved', 'IdleUnsaved'], command('save'));
        button(file, 'Load', ['DisconnectedEmpty', 'DisconnectedSaved', 'DisconnectedUnsaved', 'IdleEmpty', 'IdleSaved', 'IdleUnsaved'], openFiles);

        // Both of these cover the panel: a Windows dialog would be invisible in VR.
        var overlay = el(root, 'div', 'fr-overlay fr-hidden');

        function closeOverlay() {
            overlay.innerHTML = '';
            overlay.className = 'fr-overlay fr-hidden';
        }

        function openOverlay(title) {
            overlay.innerHTML = '';
            overlay.className = 'fr-overlay';
            el(overlay, 'div', 'fr-question', title);
        }

        function overlayButton(parent, text, onClick) {
            var node = el(parent, 'button', 'fr-btn', text);
            node.setAttribute('type', 'button');
            node.onclick = onClick;
            return node;
        }

        function ask(question, yes) {
            openOverlay(question);
            var answers = el(overlay, 'div', 'fr-row');
            overlayButton(answers, 'Yes', function () { closeOverlay(); yes(); });
            overlayButton(answers, 'No', closeOverlay);
        }

        function openFiles() {
            request('GET', '/api/files', null, function (result) {
                if (!result) { show('Flight Recorder does not answer.'); return; }

                openOverlay(result.files.length ? 'Load a recording' : 'No recording found in the save folder.');
                var list = el(overlay, 'div', 'fr-files');
                result.files.forEach(function (item) {
                    overlayButton(list, item.name + '  (' + item.date + ')', function () {
                        closeOverlay();
                        send('load', null, item.name);
                    });
                });
                overlayButton(overlay, 'Cancel', closeOverlay);
            });
        }

        // Sizes are all in em: one font size makes every control fit the window, whatever its size.
        function fit() {
            var height = root.clientHeight;
            var width = root.clientWidth;
            if (height < 50 || width < 50) { return; }
            var size = parseFloat(window.getComputedStyle(root).fontSize);
            var needed = body.offsetTop + body.offsetHeight + size * 0.5;
            var next = Math.floor(2 * Math.max(9, Math.min(width / 21, size * height / needed))) / 2;
            if (Math.abs(next - size) >= 0.5) { root.style.fontSize = next + 'px'; }
        }

        function render() {
            var name = state ? state.state : null;
            var shuttle = state ? state.shuttle : 0;
            status.textContent = !state ? 'Flight Recorder is not running'
                : shuttle ? (shuttle > 0 ? 'Fast forward x' : 'Rewind x') + Math.abs(shuttle)
                : (LABELS[name] || name);
            status.className = 'fr-status' + (name === 'Recording' ? ' fr-recording' : '');
            info.textContent = state
                ? [state.fileName || state.aircraft, state.replayAs ? 'Replay as: ' + state.replayAs : ''].filter(Boolean).join(' - ')
                : 'Start Flight Recorder on this PC.';

            buttons.forEach(function (item) {
                item.node.disabled = !state || (item.states !== null && item.states.indexOf(name) < 0);
            });

            // Winding can always be stopped, even with no replay running.
            if (shuttle) { stop.disabled = pause.disabled = false; }

            // While dragging, the timeline follows the pointer, not the application.
            if (!drag) {
                showPosition(state && state.durationMs > 0 ? state.positionMs / state.durationMs : 0);
            }
            bar.className = 'fr-bar' + (canSeek() ? '' : ' fr-off');
            record.className = 'fr-btn fr-record' + (name === 'Recording' ? ' fr-on' : '');
            play.className = 'fr-btn' + (!shuttle && REPLAYING.indexOf(name) >= 0 ? ' fr-on' : '');
            pause.className = 'fr-btn' + (!shuttle && PAUSED.indexOf(name) >= 0 ? ' fr-on' : '');
            rewind.className = 'fr-btn' + (shuttle < 0 ? ' fr-on' : '');
            forward.className = 'fr-btn' + (shuttle > 0 ? ' fr-on' : '');
            rate.textContent = state ? state.rate : 'x1';
            repeat.className = 'fr-btn' + (state && state.repeat ? ' fr-on' : '');
            fit();
        }

        // One request at a time: the next poll is planned when the previous one has ended.
        function refresh() {
            if (timer) { window.clearTimeout(timer); timer = null; }
            request('GET', '/api/state', null, function (result) {
                if (stopped) { return; }
                state = result;
                render();
                if (timer) { window.clearTimeout(timer); }
                timer = window.setTimeout(refresh, POLL_MS);
            });
        }

        render();
        refresh();

        return {
            stop: function () {
                endDrag();
                document.removeEventListener('mousemove', onMouseMove);
                document.removeEventListener('mouseup', endDrag);
                stopped = true;
                if (timer) { window.clearTimeout(timer); }
            }
        };
    }

    return { mount: mount };
}());
