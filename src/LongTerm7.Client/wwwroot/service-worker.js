// 개발용 서비스 워커: 아무것도 캐시하지 않는다. 고친 파일이 바로 보이게 하려는 것이다.
// publish하면 service-worker.published.js가 이 자리에 들어간다 (오프라인 모드, docs/design.md D13).
self.addEventListener('fetch', () => { });
