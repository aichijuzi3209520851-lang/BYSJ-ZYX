const APPEARANCE_KEY = 'appearance'
const COLORS = {
  light: { canvas: '#F4F3E9', tab: '#FFFDF7', text: '#4D6251', active: '#245441' },
  dark: { canvas: '#111F18', tab: '#1B2C22', text: '#BFCEBF', active: '#BDDEA9' }
}
const TABS = ['home', 'monitor', 'control']
let lastTabAppearance

function applyAppearance(page, hasTabBar) {
  const appearance = wx.getStorageSync(APPEARANCE_KEY) === 'dark' ? 'dark' : 'light'
  const dark = appearance === 'dark'
  const colors = COLORS[appearance]
  if (page.data.appearance !== appearance) page.setData({ appearance })
  wx.setNavigationBarColor({
    frontColor: dark || !hasTabBar ? '#ffffff' : '#000000',
    backgroundColor: hasTabBar ? colors.canvas : '#14362A'
  })
  wx.setBackgroundColor({ backgroundColor: colors.canvas })
  if (hasTabBar) {
    wx.setTabBarStyle({
      color: colors.text,
      selectedColor: colors.active,
      backgroundColor: colors.tab,
      borderStyle: dark ? 'black' : 'white'
    })
    if (lastTabAppearance !== appearance) {
      TABS.forEach((name, index) => {
        wx.setTabBarItem({
          index,
          iconPath: `/images/tab-${name}-${appearance}-off.png`,
          selectedIconPath: `/images/tab-${name}-${appearance}-on.png`
        })
      })
      lastTabAppearance = appearance
    }
  }
}

function setAppearance(page, appearance) {
  try {
    wx.setStorageSync(APPEARANCE_KEY, appearance)
  } catch (error) {
    wx.showToast({ title: '未能保存主题', icon: 'none' })
    return
  }
  applyAppearance(page, true)
}

module.exports = { applyAppearance, setAppearance }
