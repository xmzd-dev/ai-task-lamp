// The DSH runtime still decides the plan. Use its original serial link when
// the per-user tray controller isn't alive. No network endpoint is created.
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';

export class SharedLink {
  constructor(options, Native, folder = path.join(os.homedir(), 'AppData', 'Local', 'CodexLamp')) {
    this.options = options;
    this.Native = Native;
    this.folder = folder;
    this.muted = options.muted;
    this.plan = 'off';
    this.until = 0;
    this.native = null;
    this.peer = null;
    this.stopping = false;
    this.busy = false;
    this.timer = null;
  }
  get isOpen() { return this.native ? this.native.isOpen : !!this.peer?.serialReady; }

  readPeer() {
    try {
      const x = JSON.parse(fs.readFileSync(path.join(this.folder, 'controller.json'), 'utf8').replace(/^\uFEFF/, ''));
      const age = Date.now() - x.at;
      return x.online && x.id && age >= -1500 && age < 4800 ? x : null;
    } catch { return null; }
  }

  publish(online = true) {
    if (!this.peer || this.native || this.busy || (this.stopping && online)) return;
    const dst = path.join(this.folder, 'dsh.json');
    const tmp = dst + '.' + process.pid + '.tmp';
    try {
      fs.writeFileSync(tmp, JSON.stringify({id:this.peer.id, at:Date.now(), pid:process.pid,
        online, plan:this.plan, until:this.until, muted:this.muted}), 'utf8');
      fs.renameSync(tmp, dst);
    } catch (err) {
      if (this.lastError !== err.code) this.options.logger('lamp bridge: ' + err.code);
      this.lastError = err.code;
    }
  }

  start() {
    this.tick();
    this.timer = setInterval(() => this.tick(), 1000);
    this.timer.unref?.();
  }
  tick() {
    if (this.busy || this.stopping) return;
    const x = this.readPeer();
    if (x) {
      this.peer = x;
      if (this.native) {
        this.busy = true;
        const old = this.native;
        this.native = null;
        this.release = old.shutdown().catch(e => this.options.logger('serial release: ' + e.message))
          .finally(() => { this.busy = false; this.publish(); });
      } else this.publish();
    } else if (!this.native) {
      this.peer = null;
      this.native = new this.Native({...this.options, muted:this.muted});
      // Do not fall back to an unrelated single port when the tower is absent.
      this.native.resolvePort = async function() {
        const normalize = v => String(v || '').toLowerCase().replace(/^0x/, '');
        const wanted = String(this.preferredPort || 'auto').toUpperCase();
        const ports = (await this.SerialPort.list()).filter(p =>
          normalize(p.vendorId) === '1a86' && normalize(p.productId) === '5523' &&
          (wanted === 'AUTO' || wanted === p.path.toUpperCase()));
        if (ports.length !== 1) throw new Error('Select one matching CH341A in DSH_LED_PORT');
        return ports[0].path;
      };
      this.native.start();
    }
  }
  sendPlan(plan) {
    this.plan = plan;
    this.until = plan === 'idle' ? Date.now() + 6000 : 0;
    this.publish();
    return this.native?.sendPlan(plan);
  }
  allOff() {
    this.plan = 'off';
    this.until = 0;
    this.publish();
    return this.native?.allOff();
  }
  setMuted(value) {
    this.muted = Boolean(value);
    this.publish();
    return this.native?.setMuted(this.muted);
  }
  beep() { return this.native?.beep(); } // Controller times shared beeps itself.
  async shutdown() {
    this.stopping = true;
    clearInterval(this.timer);
    if (this.release) await this.release;
    this.publish(false);
    await this.native?.shutdown();
  }
}
