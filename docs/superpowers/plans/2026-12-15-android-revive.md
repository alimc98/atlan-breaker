# Android revive Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Remove `plus.atlanbr.ir` from the existing Kotlin app and build debug+release APKs.

**Architecture:** Edit `MainActivity.kt` guidance text/constants only; install Temurin JDK 17 user-locally; generate Gradle wrapper into `apps/android`; build with existing Android SDK 34.

**Tech Stack:** Kotlin 2.0.20, AGP 8.5.2, Gradle 8.9, JDK 17, compileSdk/targetSdk 34, minSdk 26.

**Spec:** `docs/superpowers/specs/2026-12-15-multiplatform-design.md` (sub-project 2)

## Global Constraints

- No `plus.atlanbr.ir` remains under `apps/android` after edits.
- VPN DNS by `SERVER_IP = 94.184.37.126` unchanged (`DnsVpnService.kt` untouched).
- Nothing pushed.

## Review Focus

- APK badges: applicationId `ir.atlanbr.dns`, versionName shows in `aapt2 dump badging`.
- Release APK builds unsigned/debug-signed acceptable for now (no user keystore yet).
- MainActivity instruction text in Persian still coherent after removing the DoT step (renumber steps).

---

### Task 1: Remove plus host from Android app

**Files:**
- Modify: `apps/android/app/src/main/java/ir/atlanbr/dns/MainActivity.kt` (delete `DOT_HOST`, `DOH_URL`; remove/adjust lines using them; keep IP guidance)

- [ ] **Step 1:** Edit constants and the two guidance lines; renumber Persian steps if needed.
- [ ] **Step 2:** `grep plus apps/android` → zero hits.

### Task 2: Toolchain + wrapper

- [ ] **Step 1:** Download Temurin JDK 17 zip from Adoptium API to `%TEMP%\jdk17`, expand, set `JAVA_HOME` for the session.
- [ ] **Step 2:** Download Gradle 8.9 bin zip to `%TEMP%`, expand.
- [ ] **Step 3:** In `apps/android`: write `local.properties` (`sdk.dir`), run `gradle wrapper --gradle-version 8.9`.
- [ ] **Step 4:** `gradlew --version` → Gradle 8.9 on JVM 17.

### Task 3: Build + verify APKs

- [ ] **Step 1:** `gradlew assembleDebug assembleRelease` → BUILD SUCCESSFUL.
- [ ] **Step 2:** Copy APKs to `dist/android/atlan-breaker-<version>-debug.apk` / `-release-unsigned.apk` (note actual names).
- [ ] **Step 3:** `aapt2 dump badging` on debug APK → package `ir.atlanbr.dns`, sdkVersion 26, targetSdkVersion 34.

### Task 4: Commit + ledger

- [ ] **Step 1:** Commit `apps/android` sources + wrapper files (not `dist/android`, gitignored) with message `Android: remove plus host guidance, add Gradle wrapper, build APK`.
- [ ] **Step 2:** Ledger line in progress.md.
