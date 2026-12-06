// pages/actuator/actuator.js
// 执行器控制页: 订阅 green/data 展示设备实时状态, 发布控制指令到 green/control
// 控制链路: 小程序 → EMQX(green/control) → PC上位机(原文转发串口) → STM32
// 固件侧约定(main.c 命令任务):
//   mode-0 / mode-1           自动/手动模式(任意时刻生效)
//   DUOJ-0 / DUOJ-1           天窗关(0°) / 天窗开(180°) —— 仅手动模式生效
//   MOTOR-0 / MOTOR-1         风扇停 / 风扇全速 —— 仅手动模式生效
const { createMqttClient, CONTROL_TOPIC } = require('../../utils/mqtt')
const { connectionData, connectionSettings } = require('../../utils/connection-settings')
const { guardLogin } = require('../../utils/auth')
const { applyAppearance } = require('../../utils/appearance')

const STATUS_TIMEOUT = 10000
const DEVICES = [
  {
    key: 'servoStatus', name: '天窗', command: 'DUOJ', onLabel: '打开', offLabel: '关闭',
    onState: '已开启', offState: '已关闭', onIcon: '/ICON/窗户-开状态.png', offIcon: '/ICON/窗户-关状态.png'
  },
  {
    key: 'motorStatus', name: '风扇', command: 'MOTOR', onLabel: '启动', offLabel: '停止',
    onState: '运行中', offState: '已停止', onIcon: '/ICON/风扇-开状态.png', offIcon: '/ICON/风扇-关状态.png'
  }
]

Page({
  ...connectionSettings,

  data: {
    ...connectionData,
    mode: null,
    devices: DEVICES,
    device: { servoStatus: null, motorStatus: null },
    deviceFresh: false,
    pendingCommand: null,
    commandResult: null,
    lastCmd: null,
    lastUpdateTime: null
  },

  /* ---------- 运行期状态(不参与渲染) ---------- */
  _client: null,          // MQTT 客户端实例

  // 首行先做登录守卫: tabBar 页面可被直接切换进来, 未登录则 reLaunch 回登录页
  onShow() {
    if (!guardLogin()) return
    applyAppearance(this, true)
    this.refreshConnectionSettings()
    if (this.data.deviceFresh && !this.isDeviceFresh()) this.setData({ deviceFresh: false })
    if (this.data.pendingCommand && Date.now() >= this.data.pendingCommand.deadline) {
      this.finishCommand('unconfirmed')
    }
  },

  onUnload() {
    clearTimeout(this._statusTimer)
    clearTimeout(this._commandTimer)
    if (this._client) this._client.destroy()
  },

  startClient(cfg) {
    if (this._client) this._client.destroy()
    clearTimeout(this._statusTimer)
    if (this.data.pendingCommand) this.finishCommand('unconfirmed')
    const source = JSON.stringify(cfg)
    if (this._activeSource !== source) {
      this._activeSource = source
      this.setData({
        mode: null,
        device: { servoStatus: null, motorStatus: null },
        lastUpdateTime: null,
        lastCmd: null,
        commandResult: null
      })
    }

    this._client = createMqttClient({
      host: cfg.host,
      port: cfg.port,
      topics: [cfg.topic],
      clientIdPrefix: 'wx_actuator_',

      onState: (state) => this.handleClientState(state),
      onSubscribed: () => {
        this.saveHistory(cfg)
      },
      onPayload: (text) => this.handleSensorJson(text),
      onLog: (level, msg) => console.log(`[${level}] ${msg}`)
    })
    this._client.connect()
  },

  handleClientState(state) {
    if (state === 'connecting') {
      this.setData({ mqttConnected: false, connecting: true, connectionFailed: false, deviceFresh: false })
    } else if (state === 'connected') {
      this.setData({ mqttConnected: true, connecting: false })
    } else if (state === 'failed' || state === 'closed') {
      // 不自动重连, 也不再弹失败/重连提示; 用户点"重连"手动发起
      clearTimeout(this._statusTimer)
      if (this.data.pendingCommand) this.finishCommand('unconfirmed')
      this.setData({ mqttConnected: false, connecting: false, connectionFailed: state === 'failed', deviceFresh: false })
    }
  },

  /* ==================== 数据处理 ==================== */

  // 解析 green/data, 只取设备状态相关字段(环境数据在传感器页展示)
  handleSensorJson(text) {
    // 指令通道的纯文本指令(mode-1/DUOJ-1/MOTOR-1)不是 JSON。正常链路下已经订阅不到,
    // 但保留这道判断: 服务器侧若有主题转换或用户填错主题, 也不会再刷解析报错。
    const raw = String(text == null ? '' : text).trim()
    if (!raw.startsWith('{')) return

    let jsonData
    try {
      jsonData = JSON.parse(raw)
    } catch (error) {
      console.error('✗ JSON解析失败:', error, raw)
      return
    }

    const { mode, servoStatus, motorStatus } = jsonData
    const reported = {
      mode: mode === 'auto' || mode === 'manual' ? mode : null,
      servoStatus: servoStatus === 'ON' || servoStatus === 'OFF' ? servoStatus : null,
      motorStatus: motorStatus === 'ON' || motorStatus === 'OFF' ? motorStatus : null
    }
    if (!reported.mode && !reported.servoStatus && !reported.motorStatus) return

    const now = new Date()
    this._lastStatusAt = now.getTime()
    clearTimeout(this._statusTimer)
    this._statusTimer = setTimeout(() => this.setData({ deviceFresh: false }), STATUS_TIMEOUT)
    this.setData({
      mode: reported.mode,
      device: { servoStatus: reported.servoStatus, motorStatus: reported.motorStatus },
      deviceFresh: this.data.mqttConnected,
      lastUpdateTime: this.formatTime(now)
    })

    const pending = this.data.pendingCommand
    if (!pending) return
    if (now.getTime() >= pending.deadline) {
      this.finishCommand('unconfirmed')
    } else if (reported[pending.key] === pending.target && this.data.mqttConnected) {
      this.finishCommand('confirmed')
    }
  },

  isDeviceFresh() {
    return this.data.deviceFresh && Date.now() - this._lastStatusAt < STATUS_TIMEOUT
  },

  setMode(e) {
    const target = e.currentTarget.dataset.mode
    if (target === this.data.mode || (target !== 'auto' && target !== 'manual')) return
    const manual = target === 'manual'
    this.sendCommand(manual ? 'mode-1' : 'mode-0', 'mode', target, manual ? '切换为手动控制' : '切换为自动联动')
  },

  setDevice(e) {
    const { key, target } = e.currentTarget.dataset
    const current = this.data.device[key]
    const device = DEVICES.find(item => item.key === key)
    if (!device || !current || current === target || this.data.mode !== 'manual') return
    if (target !== 'ON' && target !== 'OFF') return
    const turnOn = target === 'ON'
    this.sendCommand(`${device.command}-${turnOn ? 1 : 0}`, key, target,
      `${device.name}${turnOn ? device.onLabel : device.offLabel}`)
  },

  sendCommand(cmd, key, target, label) {
    if (!this.data.mqttConnected || !this._client || !this.isDeviceFresh() || this.data.pendingCommand) return

    const now = new Date()
    const lastCmd = { text: label, time: this.formatTime(now) }
    if (!this._client.publish(CONTROL_TOPIC, cmd, 1)) {
      this.setData({ lastCmd, commandResult: 'failed' })
      return
    }
    this.setData({
      lastCmd,
      pendingCommand: { key, target, deadline: now.getTime() + STATUS_TIMEOUT },
      commandResult: null
    })
    this._commandTimer = setTimeout(() => this.finishCommand('unconfirmed'), STATUS_TIMEOUT)
  },

  finishCommand(result) {
    clearTimeout(this._commandTimer)
    this.setData({ pendingCommand: null, commandResult: result })
  },

  formatTime(date) {
    const hour = date.getHours().toString().padStart(2, '0')
    const minute = date.getMinutes().toString().padStart(2, '0')
    const second = date.getSeconds().toString().padStart(2, '0')
    return `${hour}:${minute}:${second}`
  }
})
