// pages/home/home.js
const { guardLogin, clearLogin } = require('../../utils/auth')
const { applyAppearance, setAppearance } = require('../../utils/appearance')

Page({
  // 登录守卫: tabBar 页面可被直接切换进来, 每次显示都要自检
  onShow() {
    if (guardLogin()) applyAppearance(this, true)
  },

  onAppearanceTap() {
    setAppearance(this, this.data.appearance === 'dark' ? 'light' : 'dark')
  },

  // 进入传感器页
  goToSensor() {
    wx.switchTab({
      url: '/pages/sensor/sensor'
    })
  },

  // 进入执行器页
  goToActuator() {
    wx.switchTab({
      url: '/pages/actuator/actuator'
    })
  },

  // 退出登录: 二次确认后清登录态并回登录页
  onLogout() {
    wx.showModal({
      title: '退出登录',
      content: '退出后需要重新登录才能查看数据',
      confirmText: '退出',
      confirmColor: '#B9473D',
      success: (res) => {
        if (!res.confirm) return
        clearLogin()
        wx.reLaunch({ url: '/pages/login/login' })
      }
    })
  }
})
