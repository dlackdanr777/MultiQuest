# HF32 Git 등록 정리

## 기준

- Development-Rules `main`: `e5a3aedcdb8d26b8c5a4ed8d6a46cf001e372c39`
- 원본 기준/현재 HEAD: `9e3a6292f87e16eda5f08f9b31162b075a31e1bd`
- 제품 코드는 이번 정리에서 변경하지 않았다.
- commit, push, PR, reset, clean, `git add -f`, LFS 도입은 수행하지 않았다.

## 결과

`.gitignore`에 `Review/**`의 폭넓은 제외와 `Review/*/publish/**`의 좁은 허용만
추가했다. 아래 자료는 삭제하거나 이동하지 않았다.

- 제품 수정 17개와 신규 C# 2개: Git 등록 대상 유지
- 3D PNG 아이콘 12개: Git 등록 대상 유지
- `Review/<correlation_id>/publish/`: 공유 검증 기록으로 Git 등록 대상
- `Review/<correlation_id>/local/`: 대용량 ZIP, 원본 실행 로그, 시험 산출물로
  로컬에 보존하고 Git 제외
- Review 루트의 이전 원본 사본: 로컬에 보존하고 Git 제외

## 확인

- 정리 전 등록 후보: 414개
- 100 MB 초과 등록 후보: 2개
  - Debug win-x64 ZIP 286,417,595B
  - Release win-x64 ZIP 286,288,690B
- 정리 후 등록 후보: 아래 `Git-Registration.txt`의 실제 `git status`
- 정리 후 100 MB 초과 등록 후보: 0개
- 제외된 Review local/root 파일 수: 아래 `Git-Excluded.txt`의 `!!` 목록
- 현재 staging: 0개

`Git-Registration.txt`는 GitHub Desktop이 볼 수 있는 등록 후보의 정확한 목록이고,
`Git-Excluded.txt`는 로컬에 보존되지만 `git status` 기본 대상에서 빠진 목록이다.
