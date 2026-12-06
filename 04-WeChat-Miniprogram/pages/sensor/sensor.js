// pages/sensor/sensor.js
// 传感器数据页: 通过共享 MQTT 模块(utils/mqtt.js)订阅上位机发布的 JSON 数据
// 页面职责: 连接配置/历史管理 + 阈值判定展示 + 报警提醒
const { createMqttClient } = require('../../utils/mqtt')
const { connectionData, connectionSettings } = require('../../utils/connection-settings')
const { guardLogin } = require('../../utils/auth')
const { applyAppearance } = require('../../utils/appearance')

/* 统一报警阈值: 与 STM32 固件(ALARM_*_MAX) / PC 上位机保持完全一致 */
const THRESHOLDS = {
  temperature: 26,   // 温度报警上限(°C)
  humidity: 85,      // 空气湿度报警上限(%RH)
  soilMoisture: 40   // 土壤湿度报警上限(%, 过湿)
}

const DATA_TIMEOUT = 10000
const METRICS = [
  { key: 'temperature', label: '温度', unit: '°C', icon: '温度', warning: '偏高' },
  { key: 'humidity', label: '空气湿度', unit: '%RH', icon: '湿度', warning: '偏高' },
  { key: 'soilMoisture', label: '土壤湿度', unit: '%', icon: '水位', warning: '过湿' },
  { key: 'lightPercent', label: '光照强度', unit: '%', icon: '光照' }
]

function toReading(value) {
  if (typeof value !== 'number' && !(typeof value === 'string' && value.trim())) return null
  const number = Number(value)
  return Number.isFinite(number) ? number : null
}

Page({
  ...connectionSettings,

  data: {
    ...connectionData,
    sensorData: { alarmType: null, warning: false },
    readings: [],
    dataFresh: false,
    lastUpdateTime: null
  },

  /* ---------- 运行期状态(不参与渲染) ---------- */
  _client: null,           // 共享 MQTT 客户端实例
  _prevWarning: false,     // 上一帧报警状态(用于边沿触发震动)

  onShow() {
    if (!guardLogin()) return
    applyAppearance(this, true)
    this.refreshConnectionSettings()
    if (this.data.dataFresh && Date.now() - this._lastReadingAt >= DATA_TIMEOUT) {
      this.setData({ dataFresh: false })
    }
  },

  onUnload() {
    clearTimeout(this._readingTimer)
    if (this._client) this._client.destroy()
  },

  startClient(cfg) {
    const source = JSON.stringify(cfg)

    if (this._client) this._client.destroy()
    clearTimeout(this._readingTimer)
    if (this._activeSource !== source) {
      this._activeSource = source
      this._prevWarning = false
      this.setData({ lastUpdateTime: null, readings: [], sensorData: { alarmType: null, warning: false } })
    }

    this._client = createMqttClient({
      host: cfg.host,
      port: cfg.port,
      topics: [cfg.topic],
      clientIdPrefix: 'wx_sensor_',

      onState: (state) => this.handleClientState(state),
      onSubscribed: () => {
        // 订阅成功才算"连接过", 此时才写入历史记录
        this.saveHistory(cfg)
        wx.showToast({ title: '订阅成功, 开始接收数据', icon: 'success' })
      },
      onPayload: (text) => this.handleSensorJson(text),
      onLog: (level, msg) => console.log(`[${level}] ${msg}`)
    })
    this._client.connect()
  },

  // 将客户端生命周期状态映射到页面 UI
  handleClientState(state) {
    if (state === 'connecting') {
      this.setData({ mqttConnected: false, connecting: true, connectionFailed: false, dataFresh: false })
    } else if (state === 'connected') {
      this.setData({ mqttConnected: true, connecting: false })
    } else if (state === 'failed' || state === 'closed') {
      // 不自动重连, 也不再弹失败/重连提示; 用户点"重连"手动发起
      clearTimeout(this._readingTimer)
      this.setData({ mqttConnected: false, connecting: false, connectionFailed: state === 'failed', dataFresh: false })
    }
  },

  /* ==================== 数据处理 ==================== */

  // 解析 green/data 的 JSON 载荷并更新界面
  handleSensorJson(text) {
    // 指令通道的纯文本指令(mode-1/DUOJ-1/MOTOR-1)不是 JSON, 静默忽略。
    // 正常链路下已经订阅不到指令主题, 这里只是最后一道防线。
    const raw = String(text == null ? '' : text).trim()
    if (!raw.startsWith('{')) return

    let jsonData
    try {
      jsonData = JSON.parse(raw)
    } catch (error) {
      console.error('✗ JSON解析失败:', error, raw)
      return
    }

    const readings = METRICS.map(metric => {
      const rawValue = metric.key === 'soilMoisture' && jsonData.soilMoisture == null
        ? jsonData.waterLevel : jsonData[metric.key]
      const value = toReading(rawValue)
      const fault = value != null && value > THRESHOLDS[metric.key] ? metric.warning : ''
      return { ...metric, value, fault, icon: `/ICON/${metric.icon}${fault ? '_报警状态' : ''}.png` }
    })
    const polluted = jsonData.airQuality === 'bad'
    const air = polluted ? '污染' : (jsonData.airQuality === 'nice' ? '良好' : null)
    const warning = !!(jsonData.warning || jsonData.hasAlarm)
    if (!warning && !air && !readings.some(reading => reading.value != null)) return

    readings.push({
      key: 'airQuality',
      label: '空气质量',
      value: air,
      fault: polluted ? '烟雾异常' : '',
      wide: true,
      icon: polluted ? '/ICON/空气质量劣状态.png' : '/ICON/空气质量优状态.png'
    })
    const now = new Date()
    this._lastReadingAt = now.getTime()
    clearTimeout(this._readingTimer)
    this._readingTimer = setTimeout(() => this.setData({ dataFresh: false }), DATA_TIMEOUT)
    this.setData({
      readings,
      sensorData: { alarmType: jsonData.alarmType || null, warning },
      dataFresh: this.data.mqttConnected,
      lastUpdateTime: this.formatTime(now)
    })

    // 报警状态由"正常→报警"跳变时震动提醒一次, 避免持续刷屏
    if (warning && !this._prevWarning) {
      wx.vibrateShort({ type: 'heavy' })
    }
    this._prevWarning = warning
  },

  showAlarmThresholds() {
    wx.showModal({
      title: '环境报警阈值',
      content: `温度 > ${THRESHOLDS.temperature} °C\n空气湿度 > ${THRESHOLDS.humidity} %RH\n土壤湿度 > ${THRESHOLDS.soilMoisture} %\n检测到烟雾时报警。光照只监测。`,
      showCancel: false,
      confirmText: '知道了'
    })
  },

  goToActuator() {
    wx.switchTab({ url: '/pages/actuator/actuator' })
  },

  formatTime(date) {
    const hour = date.getHours().toString().padStart(2, '0')
    const minute = date.getMinutes().toString().padStart(2, '0')
    const second = date.getSeconds().toString().padStart(2, '0')
    return `${hour}:${minute}:${second}`
  }
})
