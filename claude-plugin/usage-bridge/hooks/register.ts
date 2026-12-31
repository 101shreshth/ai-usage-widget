import type { Register } from 'claude-code'

// Writes only: which limit, percent used, when it resets, and when it was read.
// Nothing about the conversation or the account leaves the session.
export const register: Register = on => {
  on('session.measure', async ($, e, next) => {
    if (e.rateLimits.length > 0) {
      const home = (await $.env.get('USERPROFILE')) ?? (await $.env.get('HOME'))
      if (home) {
        const reading = { measuredAt: new Date(await $.clock.now()).toISOString(), limits: e.rateLimits }
        await $.fs.write(`${home}/.ai-usage/claude-limits.json`, JSON.stringify(reading, null, 2))
      }
    }
    return next(e)
  }).catch(($, e, next) => next(e))

  // A session that was already running when this loads has a reading to share.
  on('session.start', async ($, e, next) => {
    const started = await next(e)
    const { rateLimits } = await $.session.usage()
    const home = (await $.env.get('USERPROFILE')) ?? (await $.env.get('HOME'))
    if (rateLimits.length > 0 && home) {
      const file = `${home}/.ai-usage/claude-limits.json`
      if (!(await $.fs.exists(file))) {
        const reading = { measuredAt: new Date(await $.clock.now()).toISOString(), limits: rateLimits }
        await $.fs.write(file, JSON.stringify(reading, null, 2))
      }
    }
    return started
  }).catch(($, e, next) => next(e))
}
