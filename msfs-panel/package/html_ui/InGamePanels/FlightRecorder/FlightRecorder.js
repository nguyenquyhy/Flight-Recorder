/* The MSFS toolbar window around the panel. All the drawing is in panel.js. */
class FlightRecorderPanelElement extends TemplateElement {
    constructor() {
        super();
        this.panel = null;
        this.fitTimer = null;
    }

    connectedCallback() {
        if (typeof super.connectedCallback === "function") {
            super.connectedCallback();
        }

        var root = this.querySelector("#FlightRecorderRoot");
        var frame = this.querySelector("#FlightRecorderFrame");
        if (root && !this.panel) {
            this.panel = FlightRecorderPanel.mount(root);

            // The frame does not size its content: follow its height when it is resized.
            this.fitTimer = window.setInterval(function () {
                if (!frame || frame.clientHeight < 100) {
                    return;
                }
                // What is left of the window below the top of the panel, title bar excluded.
                var height = frame.getBoundingClientRect().bottom - root.getBoundingClientRect().top - 6;
                if (height > 80) {
                    root.style.height = height + "px";
                }
            }, 300);
        }
    }

    disconnectedCallback() {
        if (typeof super.disconnectedCallback === "function") {
            super.disconnectedCallback();
        }

        if (this.fitTimer) {
            window.clearInterval(this.fitTimer);
            this.fitTimer = null;
        }

        if (this.panel) {
            this.panel.stop();
            this.panel = null;
        }
    }
}

window.customElements.define("ingamepanel-flightrecorder", FlightRecorderPanelElement);
checkAutoload();
