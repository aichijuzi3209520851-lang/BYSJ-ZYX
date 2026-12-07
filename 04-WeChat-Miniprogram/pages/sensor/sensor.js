// pages/sensor/sensor.js
// 传感器数据页: 通过共享 MQTT 模块(utils/mqtt.js)订阅上位机发布的 JSON 数据
// 读取上位机公布的报警和配置，保持传感器读数与配置各自的更新时间。
const { createMqttClient } = require('../../utils/mqtt')
const { connectionData, connectionSettings } = require('../../utils/connection-settings')
const { guardLogin } = require('../../utils/auth')
const { applyAppearance } = require('../../utils/appearance')

const DATA_TIMEOUT = 10000
const CONFIG_CACHE_KEY = 'alarm_config_cache'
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

function readAlarmConfig(value) {
  if (!value || value.schema !== 1 || typeof value.configVersion !== 'string' || !value.configVersion) return null
  const rows = METRICS.slice(0, 3).map(metric => {
    const rule = value[metric.key]
    if (!rule || typeof rule.enabled !== 'boolean' || !Number.isFinite(rule.max)
        || rule.max < (metric.key === 'temperature' ? -50 : 0) || rule.max > 100) return null
    return { key: metric.key, label: metric.label, rule: rule.enabled ? `> ${rule.max} ${metric.unit}` : '已停用' }
  })
  if (rows.includes(null) || !value.smoke || typeof value.smoke.enabled !== 'boolean') return null
  rows.push({ key: 'smoke', label: '烟雾', rule: value.smoke.enabled ? '检测到烟雾' : '已停用' })
  rows.push({ key: 'light', label: '光照', rule: '只监测' })
  return { version: value.configVersion, rows }
}

Page({
  ...connectionSettings,

  data: {
    ...connectionData,
    sensorData: { alarmType: null, warning: false },
    readings: [],
    dataFresh: false,
    lastUpdateTime: null,
    showAlarmConfig: false,
    alarmConfig: null,
    alarmConfigConfirmed: false
  },

  /* ---------- 运行期状态(不参与渲染) ---------- */
  _client: null,           // 共享 MQTT 客户端实例
  _prevWarning: false,     // 上一帧报警状态(用于边沿触发震动)

  onShow() {
    if (!guardLogin()) return
    applyAppearance(this, true)
    this.refreshConnectionSettings()
    if (!this._activeSource && this._savedConfig) this.loadAlarmConfigCache(JSON.stringify(this._savedConfig))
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
      this._lastReadingAt = null
      this.loadAlarmConfigCache(source)
      this.setData({ lastUpdateTime: null, readings: [], sensorData: { alarmType: null, warning: false } })
    }

    const configTopic = /[+#]/.test(cfg.topic) ? null : cfg.topic + '/config'
    let receivedOnConnection = false
    this._client = createMqttClient({
      host: cfg.host,
      port: cfg.port,
      topics: configTopic ? [cfg.topic, configTopic] : [cfg.topic],
      clientIdPrefix: 'wx_sensor_',

      onState: (state) => {
        this.handleClientState(state, receivedOnConnection)
        if (state === 'connected') this.saveHistory(cfg)
      },
      onPayload: (text, topic) => {
        if (topic === configTopic) this.handleAlarmConfig(text, source)
        else if (topic === cfg.topic || !configTopic) {
          receivedOnConnection = this.handleSensorJson(text) || receivedOnConnection
        }
      },
      onLog: (level, msg) => console.log(`[${level}] ${msg}`)
    })
    this._client.connect()
  },

  // 将客户端生命周期状态映射到页面 UI
  handleClientState(state, receivedOnConnection) {
    if (state === 'connecting') {
      this.setData({ mqttConnected: false, connecting: true, connectionFailed: false, dataFresh: false, alarmConfigConfirmed: false })
    } else if (state === 'connected') {
      this.setData({ mqttConnected: true, connecting: false,
        dataFresh: !!receivedOnConnection && Date.now() - this._lastReadingAt < DATA_TIMEOUT })
    } else if (state === 'failed' || state === 'closed') {
      // 不自动重连, 也不再弹失败/重连提示; 用户点"重连"手动发起
      clearTimeout(this._readingTimer)
      this.setData({ mqttConnected: false, connecting: false, connectionFailed: state === 'failed', dataFresh: false, alarmConfigConfirmed: false })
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

    const alarms = jsonData.alarmStatus || {}
    const readings = METRICS.map(metric => {
      const rawValue = metric.key === 'soilMoisture' && jsonData.soilMoisture == null
        ? jsonData.waterLevel : jsonData[metric.key]
      const value = toReading(rawValue)
      const status = alarms[metric.key] || null
      const fault = status === 'alarm' ? metric.warning : ''
      return { ...metric, value, fault, status, icon: `/ICON/${metric.icon}${fault ? '_报警状态' : ''}.png` }
    })
    const polluted = jsonData.airQuality === 'bad'
    const air = polluted ? '污染' : (jsonData.airQuality === 'nice' ? '良好' : null)
    const smokeStatus = alarms.smoke || null
    const warning = jsonData.hasAlarm === true || (jsonData.hasAlarm == null && jsonData.warning === true)
    if (!warning && !air && !readings.some(reading => reading.value != null) && !jsonData.configVersion) return

    readings.push({
      key: 'airQuality',
      label: '空气质量',
      value: air,
      fault: smokeStatus === 'alarm' ? '烟雾异常' : '',
      status: smokeStatus,
      wide: true,
      icon: polluted ? '/ICON/空气质量劣状态.png' : '/ICON/空气质量优状态.png'
    })
    const now = new Date()
    this._lastReadingAt = now.getTime()
    clearTimeout(this._readingTimer)
    this._readingTimer = setTimeout(() => this.setData({ dataFresh: false }), DATA_TIMEOUT)
    this.setData({
      readings,
      sensorData: { alarmType: jsonData.alarmType || null, warning, configVersion: jsonData.configVersion || null },
      dataFresh: this.data.mqttConnected,
      lastUpdateTime: this.formatTime(now)
    })

    // 报警状态由"正常→报警"跳变时震动提醒一次, 避免持续刷屏
    if (warning && !this._prevWarning) {
      wx.vibrateShort({ type: 'heavy' })
    }
    this._prevWarning = warning
    return true
  },

  loadAlarmConfigCache(source) {
    let alarmConfig = null
    try {
      const cache = wx.getStorageSync(CONFIG_CACHE_KEY)
      if (cache && cache.source === source) alarmConfig = readAlarmConfig(cache.config)
    } catch (error) {
      console.warn('读取上次阈值失败', error)
    }
    this.setData({ alarmConfig, alarmConfigConfirmed: false })
  },

  handleAlarmConfig(text, source) {
    try {
      const config = JSON.parse(text)
      const alarmConfig = readAlarmConfig(config)
      if (!alarmConfig) return
      this.setData({ alarmConfig, alarmConfigConfirmed: true })
      wx.setStorageSync(CONFIG_CACHE_KEY, { source, config })
    } catch (error) {
      console.warn('读取或缓存报警阈值失败', error)
    }
  },

  showAlarmThresholds() {
    this.setData({ showAlarmConfig: true })
  },

  closeAlarmThresholds() {
    this.setData({ showAlarmConfig: false })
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
