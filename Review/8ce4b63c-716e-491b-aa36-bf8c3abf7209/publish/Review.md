# HF31V Manager Review

R1 commit `d7eb8087b0c3267d238747948e80f4fd32eee628` 위에 HF31V UI 차이분 12파일과 test-only isolation 5파일 경로를 적용했다. Debug/Release 0 오류, fixture 9,526/9,526, Identity 115/115, Integration 20대 18/18이 통과했다.

실제 WPF STA + loopback RTSP에서 1/4/10/20창, 2창 30회, F11, minimize/restore, stop-close race가 통과했고 최종 PLAY delta 0, RTSP client 1, pending 0, native lifetime 20/20 해제였다.

1개 100% DPI display에서 820×500 minimum, 1366×768, 1920×1032를 캡처했다. 125/150/200%, 3840×2160, multi-monitor, physical touch/E-board/Quest는 NOT_RUN이다.

상세 증거: `C:\Users\PC\Downloads\MQ-HF31V-20261229-182303`.
