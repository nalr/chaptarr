// Only decides what to show. The server refuses everything a limited user may not do.
export default function isLimitedUser() {
  return !!window.Chaptarr && window.Chaptarr.role === 'limited';
}
