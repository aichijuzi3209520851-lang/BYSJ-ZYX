// pages/login/login.js
// 登入页: 教学/毕设简化鉴权 —— 账号密码在本页内部硬编码比对, 不接后端
// 登录成功后把标记写入本地存储(utils/auth.js), 再 switchTab 进首页;
// 已登录用户再次打开小程序时, onLoad 直接跳首页, 不再看到本页

const { isLoggedIn, saveLogin } = require('../../utils/auth')
const { applyAppearance } = require('../../utils/appearance')

/* 本地比对常量: 本项目是教学/毕设的简化鉴权, 不做后端校验, 也不在界面上暴露 */
const ACCOUNT = 'zyx'
const PASSWORD = 'zyx'

Page({
  data: {
    account: '',
    password: '',
    ready: false,       // 登录态判定完成后才显示表单, 避免已登录用户瞥见表单
    submitting: false,
    errorField: '',
    errorMessage: '',
    passwordFocused: false
  },

  onLoad() {
    // 已有登录态: 直接回 tabBar 首页, 登录卡不渲染
    if (isLoggedIn()) {
      wx.switchTab({
        url: '/pages/home/home',
        // 极端情况下 switchTab 可能失败(app 冷启动时序), 兜底显示表单, 避免停在空白页
        fail: () => {
          this.setData({ ready: true })
        }
      })
      return
    }
    this.setData({ ready: true })
  },

  onShow() {
    applyAppearance(this, false)
  },

  // 账号输入
  onAccountInput(e) {
    const patch = { account: e.detail.value }
    if (this.data.errorField !== 'password') patch.errorField = ''
    this.setData(patch)
  },

  // 密码输入
  onPasswordInput(e) {
    const patch = { password: e.detail.value }
    if (this.data.errorField !== 'account') patch.errorField = ''
    this.setData(patch)
  },

  focusPassword() {
    this.setData({ passwordFocused: true })
  },

  blurPassword() {
    this.setData({ passwordFocused: false })
  },

  // 点击登录 / 键盘确认
  onLogin() {
    if (this.data.submitting) return

    const account = (this.data.account || '').trim()
    const password = (this.data.password || '').trim()

    if (!account) {
      this.setData({ errorField: 'account', errorMessage: '请输入账号' })
      return
    }
    if (!password) {
      this.setData({ errorField: 'password', errorMessage: '请输入密码' })
      return
    }

    // 本地比对(明文比较, 不做哈希: 本项目不含敏感数据)
    if (account !== ACCOUNT || password !== PASSWORD) {
      this.setData({ errorField: 'form', errorMessage: '账号或密码不正确，请重新输入。' })
      return
    }

    this.setData({ submitting: true, errorField: '' })
    saveLogin()

    wx.switchTab({
      url: '/pages/home/home',
      success: () => this.setData({ account: '', password: '' }),
      fail: () => this.setData({ errorField: 'form', errorMessage: '暂时无法进入首页，请重试。' }),
      complete: () => {
        this.setData({ submitting: false })
      }
    })
  }
})
