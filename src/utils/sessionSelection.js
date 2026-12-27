// Only a confirmed desktop ID can supersede the log-based selection. Titles can repeat.
export function selectMonitorSession(overview, pinned, enabled = overview?.settings?.capsuleEnabled) {
  const { sessions = [], capsule } = overview || {}
  const foreground = enabled && capsule?.available && capsule.enabled && capsule.sessionId
    && ['ready', 'narrow', 'background'].includes(capsule.state)
    && sessions.find(s => s.id === capsule.sessionId)
  const auto = foreground || sessions.find(s => s.isActive) || sessions.find(s => s.source === 'vscode') || sessions[0]
  const session = (pinned && sessions.find(s => s.id === pinned)) || auto
  return { session, auto, followForeground: Boolean(foreground) }
}
