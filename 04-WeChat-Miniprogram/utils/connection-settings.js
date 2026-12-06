const { DEFAULT_DATA_TOPIC, isControlTopic, describeHostRisk } = require('./mqtt')

const CONFIG_KEY = 'mqtt_config'
const HISTORY_KEY = 'mqtt_history'
const HISTORY_MAX = 5
const EMPTY_CONFIG = { host: '', port: '8083', topic: '' }

function normalize(config) {
  return {
    host: String(config.host || '').trim(),
    port: String(config.port == null ? EMPTY_CONFIG.port : config.port).trim(),
    topic: String(config.topic || '').trim()
  }
}

function readConfig() {
  const saved = wx.getStorageSync(CONFIG_KEY) || {
    host: wx.getStorageSync('mqtt_host'),
    port: wx.getStorageSync('mqtt_port') || EMPTY_CONFIG.port,
    topic: wx.getStorageSync('mqtt_topic')
  }
  const config = normalize(saved)
  if (isControlTopic(config.topic)) config.topic = ''
  return config
}

function readHistory() {
  const history = wx.getStorageSync(HISTORY_KEY)
  return Array.isArray(history) ? history : []
}

function historyKey({ host, port, topic }) {
  return JSON.stringify([host, port, topic])
}

const connectionData = {
  mqttConnected: false,
  connecting: false,
  connectionFailed: false,
  showConfig: false,
  hasSavedConfig: false,
  draft: { ...EMPTY_CONFIG },
  hostHint: '',
  configError: null,
  dataTopicDefault: DEFAULT_DATA_TOPIC,
  history: []
}

const connectionSettings = {
  refreshConnectionSettings() {
    try {
      this._savedConfig = readConfig()
      const { host, port, topic } = this._savedConfig
      this.setData({ hasSavedConfig: !!(host && port && topic) })
      this.updateVisibleHistory(readHistory())
    } catch (error) {
      console.error('读取连接设置失败:', error)
    }
  },

  updateVisibleHistory(history) {
    this.setData({
      history: history.map(item => ({ ...item, key: historyKey(item) }))
    })
  },

  saveHistory(config) {
    try {
      const key = historyKey(config)
      const entries = readHistory().filter(item => historyKey(item) !== key)
      const history = [config, ...entries].slice(0, HISTORY_MAX)
      wx.setStorageSync(HISTORY_KEY, history)
      this.updateVisibleHistory(history)
    } catch (error) {
      console.error('保存连接历史失败:', error)
    }
  },

  onHistoryTap(e) {
    const item = this.data.history[e.currentTarget.dataset.index]
    if (!item) return
    const draft = normalize(item)
    if (isControlTopic(draft.topic)) draft.topic = ''
    this.setData({ draft, hostHint: describeHostRisk(draft.host).message, configError: null })
  },

  onHistoryRemove(e) {
    const { index } = e.currentTarget.dataset
    const history = this.data.history
      .filter((_, i) => i !== index)
      .map(normalize)
    try {
      wx.setStorageSync(HISTORY_KEY, history)
      this.updateVisibleHistory(history)
    } catch (error) {
      wx.showToast({ title: '未能移除连接历史', icon: 'none' })
    }
  },

  showMqttConfig() {
    if (this.data.connecting || this.data.mqttConnected) return
    const draft = this._savedConfig || EMPTY_CONFIG
    this.setData({
      draft: { ...draft },
      hostHint: draft.host ? describeHostRisk(draft.host).message : '',
      configError: null,
      showConfig: true
    })
  },

  hideConfig() {
    this.setData({ showConfig: false })
  },

  stopPropagation() {},

  onConfigInput(e) {
    const { field } = e.currentTarget.dataset
    const value = e.detail.value
    const patch = { ['draft.' + field]: value, configError: null }
    if (field === 'host') patch.hostHint = value.trim() ? describeHostRisk(value).message : ''
    this.setData(patch)
  },

  saveConfigAndConnect() {
    if (!this.data.showConfig || this.data.connecting) return
    const config = normalize(this.data.draft)
    let error = null
    if (!config.host) {
      error = { field: 'host', message: '请填写服务器地址。' }
    } else if (!/^\d{1,5}$/.test(config.port) || Number(config.port) < 1 || Number(config.port) > 65535) {
      error = { field: 'port', message: '请填写 1 到 65535 之间的端口。' }
    } else if (!config.topic || isControlTopic(config.topic)) {
      error = { field: 'topic', message: '请填写上位机发布的数据主题，例如 ' + DEFAULT_DATA_TOPIC + '。' }
    }
    if (error) {
      this.setData({ configError: error })
      return
    }

    const risk = describeHostRisk(config.host)
    if (risk.level === 'block') {
      this.setData({ configError: { field: 'host', message: risk.message } })
    } else if (risk.level === 'warn') {
      wx.showModal({
        title: '核对服务器地址',
        content: risk.message,
        confirmText: '仍然使用',
        cancelText: '返回修改',
        success: (res) => {
          if (res.confirm) this.applyConnectionSettings(config)
        }
      })
    } else {
      this.applyConnectionSettings(config)
    }
  },

  applyConnectionSettings(config) {
    if (!this.data.showConfig || this.data.connecting) return
    try {
      wx.setStorageSync(CONFIG_KEY, config)
    } catch (error) {
      this.setData({ configError: { field: 'form', message: '连接设置保存失败，请重试。' } })
      return
    }
    this._savedConfig = config
    this.setData({ hasSavedConfig: true, showConfig: false })
    this.startClient(config)
  },

  onConnBtnTap() {
    if (this.data.connecting) return
    if (this.data.mqttConnected) {
      this._client.disconnect()
      wx.showToast({ title: '已断开连接', icon: 'none' })
    } else if (this.data.hasSavedConfig) {
      this.startClient(this._savedConfig)
    } else {
      this.showMqttConfig()
    }
  }
}

module.exports = { connectionData, connectionSettings }
