Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"

SetCompressor /SOLID lzma

; ==== LIBRARY BEGIN (also extracted verbatim by the isolated QA harness) ====
!define APP_NAME "UaSwitch"
; The version comes only from src/AssemblyInfo.cs (there is no second copy to keep in sync).
; A missing attribute makes !searchparse fail the build.
!searchparse /file "..\src\AssemblyInfo.cs" '[assembly: AssemblyInformationalVersion("' APP_VERSION '")]'
!searchparse /file "..\src\AssemblyInfo.cs" '[assembly: AssemblyFileVersion("' APP_FILE_VERSION '")]'
!define APP_PUBLISHER "Ruslan Pichkar"
!define APP_EXE "UaSwitch.exe"
!define START_MENU_GROUP "UaSwitch"
!define APP_MUTEX "Local\UaSwitch.SingleInstance"
!define STAGE_NAME ".UaSwitch.install-stage"

; The QA harness overrides these so it never touches the real profile.
!ifndef UNINSTALL_KEY
  !define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_NAME}"
!endif
!ifndef RUN_KEY
  !define RUN_KEY "Software\Microsoft\Windows\CurrentVersion\Run"
!endif
!ifndef SM_DIR
  !define SM_DIR "$SMPROGRAMS\${START_MENU_GROUP}"
!endif
!ifndef SRC_DIR
  !define SRC_DIR "..\out"
!endif

; Shown when the installed UaSwitch.exe cannot be opened exclusively: normally it is
; running, otherwise something (for example an antivirus) holds it briefly.
!define MSG_IMAGE_BUSY "Не вдалося безпечно відкрити встановлений UaSwitch.exe: імовірно, UaSwitch запущено. Закрийте його й повторіть. Portable-копії в інших теках не блокують операцію. Якщо програму закрито, файл може бути ненадовго зайнятий (наприклад, антивірусом): повторіть спробу за мить."

; File identity classification.
!define ID_DIFFERENT 0
!define ID_SAME 1
!define ID_UNKNOWN 2

Var gAppMutex
Var gInstallerMutex
Var gInstallerOwned
Var gLocksOk
Var gSidBuffer
Var gSidStringPointer
Var gMutexName
Var gWinError
Var gWaitResult
Var gFatalMessage
Var gImageState
Var gTokenHandle
Var gCmpA
Var gCmpB
Var gCmpResult
Var gCmpHA
Var gCmpHB
Var gCmpBufA
Var gCmpBufB
Var gCopySrc
Var gCopyTmp
Var gCopyDst
Var gStageDir
Var gInstallDirCreated
Var gName
Var gTxOk
Var gRollbackOk
Var gFileVersion
Var gSnapHandle
Var gSnapOpen
Var gRegName
Var gRegPath
Var gRegState
Var gRegKeyHandle
Var gRegType
Var gRegValueSize
Var gRegBufferSize
Var gRegBuffer
Var gRegData
Var gRunCandidate
Var gJournalBuffer
Var gJournalHandle
Var gJournalSize
Var gJournalOffset
Var gJournalPtr
Var gJournalValue
Var gJournalByte
Var gJournalIndex
Var gJournalState
Var gJournalKeyState
Var gJournalCrc
Var gJournalIoOk
Var gJournalDataPointer
Var gJournalRegType
Var gJournalRegSize
Var gJournalLoops
Var gJournalPath
Var gJournalDataLimit
Var gRunEmbeddedNul
!ifdef TEST_HOOKS
  Var gTestFail
  Var gTestImageLock
!endif

; Test-only failure/crash injection. Expands to nothing in the shipped installer.
!macro TEST_POINT POINT LABEL
  !ifdef TEST_HOOKS
    StrCmp $gTestFail "crash:${POINT}" 0 ${LABEL}_${POINT}_not_crash
    System::Call 'kernel32::ExitProcess(i 99)'
${LABEL}_${POINT}_not_crash:
    StrCmp $gTestFail "fail:${POINT}" 0 ${LABEL}_${POINT}_not_fail
    StrCpy $gFatalMessage "test failure at ${POINT}"
    Goto ${LABEL}
${LABEL}_${POINT}_not_fail:
    StrCmp $gTestFail "lock:${POINT}" 0 ${LABEL}_${POINT}_not_lock
    System::Call 'kernel32::CreateFileW(w "$INSTDIR\${APP_EXE}", i 0x80000000, i 0, p 0, i 3, i 0x80, p 0) p .r0 ?e'
    Pop $gWinError
    StrCmp $0 0 ${LABEL}_${POINT}_not_lock
    StrCmp $0 -1 ${LABEL}_${POINT}_not_lock
    StrCpy $gTestImageLock $0
${LABEL}_${POINT}_not_lock:
  !endif
!macroend

; ---------------------------------------------------------------------------
; Locks: a SID-scoped global mutex serializes installers/uninstallers across
; sessions. The application mutex is a separate, non-owner handle.
; ---------------------------------------------------------------------------
!macro DEFINE_LOCK_FUNCTIONS PREFIX
Function ${PREFIX}AcquireLocks
  StrCpy $gLocksOk 0
  StrCpy $gInstallerOwned 0
  StrCpy $gAppMutex 0
  StrCpy $gInstallerMutex 0

  System::Call 'kernel32::GetCurrentProcess() p .r0'
  System::Call 'advapi32::OpenProcessToken(p r0, i 8, *p .r1) i .r2 ?e'
  Pop $gWinError
  StrCmp $2 0 lock_failed
  StrCpy $gTokenHandle $1

  System::Alloc 1024
  Pop $gSidBuffer
  StrCmp $gSidBuffer 0 lock_failed
  System::Call 'advapi32::GetTokenInformation(p r1, i 1, p $gSidBuffer, i 1024, *i 0 .r3) i .r2 ?e'
  Pop $gWinError
  StrCmp $2 0 lock_failed
  System::Call '*$gSidBuffer(p .r3, i .r4)'
  System::Call 'advapi32::ConvertSidToStringSidW(p r3, *p .r5) i .r2 ?e'
  Pop $gWinError
  StrCmp $2 0 lock_failed
  StrCpy $gSidStringPointer $5
  System::Call 'kernel32::lstrcpyW(t .r6, p $gSidStringPointer) p .r7'
  StrCpy $gMutexName "Global\UaSwitch.Setup.$6"

  System::Call 'kernel32::LocalFree(p $gSidStringPointer) p .r7'
  StrCpy $gSidStringPointer 0
  System::Call 'kernel32::CloseHandle(p r1) i .r7'
  StrCpy $gTokenHandle 0
  System::Free $gSidBuffer
  StrCpy $gSidBuffer 0

  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "$gMutexName") p .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 lock_failed
  StrCpy $gInstallerMutex $0
  System::Call 'kernel32::WaitForSingleObject(p r0, i 30000) i .r1 ?e'
  Pop $gWinError
  StrCpy $gWaitResult $1
  StrCmp $1 0 installer_owned
  StrCmp $1 128 installer_owned
  ; WAIT_TIMEOUT, WAIT_FAILED, and unexpected values all fail closed.
  Goto lock_failed
installer_owned:
  StrCpy $gInstallerOwned 1

  ; ERROR_ALREADY_EXISTS still returns a valid handle; retain it until exit.
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "${APP_MUTEX}") p .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 lock_failed
  StrCpy $gAppMutex $0
  StrCpy $gLocksOk 1
  Return

lock_failed:
  StrCpy $gLocksOk 0
  Call ${PREFIX}ReleaseLocks
  Return
FunctionEnd

Function ${PREFIX}ReleaseLocks
  StrCmp $gSidStringPointer 0 no_sid_string
  System::Call 'kernel32::LocalFree(p $gSidStringPointer) p .r0'
  StrCpy $gSidStringPointer 0
no_sid_string:
  StrCmp $gTokenHandle 0 no_token
  System::Call 'kernel32::CloseHandle(p $gTokenHandle) i .r0'
  StrCpy $gTokenHandle 0
no_token:
  StrCmp $gSidBuffer 0 no_sid_buffer
  System::Free $gSidBuffer
  StrCpy $gSidBuffer 0
no_sid_buffer:
  StrCmp $gInstallerOwned 1 0 release_app
  System::Call 'kernel32::ReleaseMutex(p $gInstallerMutex) i .r0 ?e'
  Pop $gWinError
  StrCpy $gInstallerOwned 0
release_app:
  StrCmp $gAppMutex 0 release_installer
  System::Call 'kernel32::CloseHandle(p $gAppMutex) i .r0'
  StrCpy $gAppMutex 0
release_installer:
  StrCmp $gInstallerMutex 0 release_done
  System::Call 'kernel32::CloseHandle(p $gInstallerMutex) i .r0'
  StrCpy $gInstallerMutex 0
release_done:
FunctionEnd
!macroend

; ---------------------------------------------------------------------------
; Byte-for-byte comparison of two files. gCmpResult: ID_SAME (identical),
; ID_DIFFERENT (readable and different) or ID_UNKNOWN (any I/O failure).
; ---------------------------------------------------------------------------
!macro DEFINE_COMPARE_FUNCTION PREFIX
Function ${PREFIX}FilesIdentical
  StrCpy $gCmpResult ${ID_UNKNOWN}
  StrCpy $gCmpHA 0
  StrCpy $gCmpHB 0
  StrCpy $gCmpBufA 0
  StrCpy $gCmpBufB 0

  System::Call 'kernel32::CreateFileW(w "$gCmpA", i 1, i 1, p 0, i 3, i 0, p 0) p .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 cmp_cleanup
  StrCmp $0 -1 cmp_cleanup
  StrCpy $gCmpHA $0
  System::Call 'kernel32::CreateFileW(w "$gCmpB", i 1, i 1, p 0, i 3, i 0, p 0) p .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 cmp_cleanup
  StrCmp $0 -1 cmp_cleanup
  StrCpy $gCmpHB $0

  System::Alloc 65536
  Pop $gCmpBufA
  StrCmp $gCmpBufA 0 cmp_cleanup
  System::Alloc 65536
  Pop $gCmpBufB
  StrCmp $gCmpBufB 0 cmp_cleanup

cmp_loop:
  System::Call 'kernel32::ReadFile(p $gCmpHA, p $gCmpBufA, i 65536, *i .r1, p 0) i .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 cmp_cleanup
  System::Call 'kernel32::ReadFile(p $gCmpHB, p $gCmpBufB, i 65536, *i .r2, p 0) i .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 cmp_cleanup
  StrCmp $1 $2 0 cmp_different
  StrCmp $1 0 cmp_same
  System::Call 'ntdll::RtlCompareMemory(p $gCmpBufA, p $gCmpBufB, p r1) p .r3'
  StrCmp $3 $1 cmp_loop cmp_different

cmp_same:
  StrCpy $gCmpResult ${ID_SAME}
  Goto cmp_cleanup
cmp_different:
  StrCpy $gCmpResult ${ID_DIFFERENT}

cmp_cleanup:
  StrCmp $gCmpHA 0 cmp_close_b
  System::Call 'kernel32::CloseHandle(p $gCmpHA) i .r0'
  StrCpy $gCmpHA 0
cmp_close_b:
  StrCmp $gCmpHB 0 cmp_free_a
  System::Call 'kernel32::CloseHandle(p $gCmpHB) i .r0'
  StrCpy $gCmpHB 0
cmp_free_a:
  StrCmp $gCmpBufA 0 cmp_free_b
  System::Free $gCmpBufA
  StrCpy $gCmpBufA 0
cmp_free_b:
  StrCmp $gCmpBufB 0 cmp_done
  System::Free $gCmpBufB
  StrCpy $gCmpBufB 0
cmp_done:
FunctionEnd
!macroend

; A writable open without sharing detects a running image on Windows (a read
; open alone can succeed). Aliases share the same file lock. Any result other
; than success or FILE_NOT_FOUND is unknown and fails closed.
!macro DEFINE_IMAGE_CHECK PREFIX
Function ${PREFIX}CheckInstalledImage
  StrCpy $gImageState 2
  System::Call 'kernel32::CreateFileW(w "$INSTDIR\${APP_EXE}", i 0x40000000, i 0, p 0, i 3, i 0x80, p 0) p .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 image_probe_failed
  StrCmp $0 -1 image_probe_failed
  System::Call 'kernel32::CloseHandle(p r0) i .r1 ?e'
  Pop $gWinError
  StrCmp $1 0 image_probe_done
  StrCpy $gImageState 0
  Return
image_probe_failed:
  StrCmp $gWinError 2 image_probe_missing
  StrCmp $gWinError 3 image_probe_missing
  Return
image_probe_missing:
  StrCpy $gImageState 0
image_probe_done:
FunctionEnd
!macroend

!insertmacro DEFINE_LOCK_FUNCTIONS ""
!insertmacro DEFINE_LOCK_FUNCTIONS "un."
!insertmacro DEFINE_COMPARE_FUNCTION ""
!insertmacro DEFINE_IMAGE_CHECK ""
!insertmacro DEFINE_IMAGE_CHECK "un."

; ---------------------------------------------------------------------------
; Transaction design (install).
;   $INSTDIR\.UaSwitch.install-stage\ is the persistent journal:
;     <name>.new        staged payload (never trusted until validated)
;     <name>.bak        verified byte-identical copy of the previous file
;     <name>.replacing  written BEFORE the file is replaced
;     reg.snapshot      previous registration (UTF-16, complete only once renamed)
;     smdir.created     Start Menu folder this transaction created
;     tx.committed      written after everything succeeded
;   Without tx.committed, any later run rolls the transaction back. Only names
;   listed here are ever deleted from the stage directory.
; ---------------------------------------------------------------------------
; Runs FN for one payload file name. NAME is passed to FN in gName.
!macro PAYLOAD_NAME FN NAME
  StrCpy $gName "${NAME}"
  Call ${FN}
!macroend

; The payload file names, in the order they are processed. Uninstall.exe is last.
!macro PAYLOAD_ALL FN
  !insertmacro PAYLOAD_NAME ${FN} "${APP_EXE}"
  !insertmacro PAYLOAD_NAME ${FN} "README.txt"
  !insertmacro PAYLOAD_NAME ${FN} "LICENSE.txt"
  !insertmacro PAYLOAD_NAME ${FN} "THIRD-PARTY-NOTICES.txt"
  !insertmacro PAYLOAD_NAME ${FN} "Uninstall.exe"
!macroend

; Same order, but jumps to LABEL as soon as FN leaves gTxOk <> 1.
!macro PAYLOAD_STEP FN LABEL NAME
  !insertmacro PAYLOAD_NAME ${FN} "${NAME}"
  StrCmp $gTxOk 1 +2
  Goto ${LABEL}
!macroend
!macro PAYLOAD_STOP FN LABEL
  !insertmacro PAYLOAD_STEP ${FN} ${LABEL} "${APP_EXE}"
  !insertmacro PAYLOAD_STEP ${FN} ${LABEL} "README.txt"
  !insertmacro PAYLOAD_STEP ${FN} ${LABEL} "LICENSE.txt"
  !insertmacro PAYLOAD_STEP ${FN} ${LABEL} "THIRD-PARTY-NOTICES.txt"
  !insertmacro PAYLOAD_STEP ${FN} ${LABEL} "Uninstall.exe"
!macroend

Function CleanupOne
  Delete "$gStageDir\$gName.new"
  Delete "$gStageDir\$gName.bak"
  Delete "$gStageDir\$gName.bak.tmp"
  Delete "$gStageDir\$gName.replacing"
FunctionEnd

; Removes only names this installer creates. An unknown file keeps the directory.
Function CleanupStage
  SetOutPath "$TEMP"
  IfFileExists "$gStageDir\instdir.created" 0 +2
  StrCpy $gInstallDirCreated 1
  !insertmacro PAYLOAD_ALL CleanupOne
  Delete "$gStageDir\reg.snapshot"
  Delete "$gStageDir\reg.snapshot.tmp"
  Delete "$gStageDir\lnk.bak"
  Delete "$gStageDir\lnk.bak.tmp"
  Delete "$gStageDir\lnk.restore.tmp"
  Delete "$gStageDir\UaSwitch.lnk.new.lnk"
  Delete "$gStageDir\lnk.replacing"
  Delete "$gStageDir\smdir.created"
  Delete "$gStageDir\instdir.created"
  Delete "$gStageDir\tx.committed"
  RMDir "$gStageDir"
  StrCmp $gInstallDirCreated 1 0 cleanup_stage_done
  RMDir "$INSTDIR"
cleanup_stage_done:
FunctionEnd

Function ValidateStaged
  StrCpy $gTxOk 0
  ClearErrors
  FileOpen $0 "$gStageDir\${APP_EXE}.new" r
  IfErrors staged_invalid
  FileReadByte $0 $1
  IfErrors staged_close_invalid
  FileReadByte $0 $2
  IfErrors staged_close_invalid
  FileClose $0
  StrCmp $1 77 0 staged_invalid
  StrCmp $2 90 0 staged_invalid
  ${GetFileVersion} "$gStageDir\${APP_EXE}.new" $gFileVersion
  IfErrors staged_invalid
  StrCmp $gFileVersion "${APP_FILE_VERSION}" 0 staged_invalid
  IfFileExists "$gStageDir\README.txt.new" 0 staged_invalid
  IfFileExists "$gStageDir\LICENSE.txt.new" 0 staged_invalid
  IfFileExists "$gStageDir\THIRD-PARTY-NOTICES.txt.new" 0 staged_invalid
  IfFileExists "$gStageDir\Uninstall.exe.new" 0 staged_invalid
  StrCpy $gTxOk 1
  Return
staged_close_invalid:
  FileClose $0
staged_invalid:
FunctionEnd

; Registry state helpers return ABSENT=0, PRESENT=1, UNKNOWN=2 in gRegState.
; Any error other than "not found" is UNKNOWN, never ABSENT.
!macro DEFINE_REG_STATE PREFIX
Function ${PREFIX}RegKeyState
  StrCpy $gRegState 2
  StrCpy $gRegKeyHandle 0
  System::Call 'advapi32::RegOpenKeyExW(p -2147483647, w "$gRegPath", i 0, i 1, *p .r0) i .r1'
  StrCmp $1 2 key_absent
  StrCmp $1 0 0 key_done
  StrCpy $gRegKeyHandle $0
  System::Call 'advapi32::RegCloseKey(p $gRegKeyHandle) i .r1'
  StrCpy $gRegKeyHandle 0
  StrCmp $1 0 0 key_done
  StrCpy $gRegState 1
  Return
key_absent:
  StrCpy $gRegState 0
key_done:
FunctionEnd

; Also returns the value type in gRegType and its byte size in gRegValueSize.
Function ${PREFIX}RegValueState
  StrCpy $gRegState 2
  StrCpy $gRegKeyHandle 0
  System::Call 'advapi32::RegOpenKeyExW(p -2147483647, w "$gRegPath", i 0, i 1, *p .r0) i .r1'
  StrCmp $1 2 absent
  StrCmp $1 0 0 done
  StrCpy $gRegKeyHandle $0
  StrCpy $gRegType 0
  StrCpy $gRegValueSize 0
  System::Call 'advapi32::RegQueryValueExW(p $gRegKeyHandle, w "$gRegName", p 0, *i .r2, p 0, *i .r3) i .r1'
  StrCmp $1 2 close_absent
  StrCmp $1 0 0 close
  StrCpy $gRegType $2
  StrCpy $gRegValueSize $3
  StrCpy $gRegState 1
  Goto close
close_absent:
  StrCpy $gRegState 0
close:
  System::Call 'advapi32::RegCloseKey(p $gRegKeyHandle) i .r5'
  StrCpy $gRegKeyHandle 0
  StrCmp $5 0 done
  StrCpy $gRegState 2
  Return
absent:
  StrCpy $gRegState 0
done:
FunctionEnd
!macroend
!insertmacro DEFINE_REG_STATE ""
!insertmacro DEFINE_REG_STATE "un."
!macro DEFINE_READ_REG_RAW PREFIX
Function ${PREFIX}ReadRegRaw
  StrCpy $gRegData ""
  StrCpy $gRegState 2
  StrCpy $gRegKeyHandle 0
  StrCpy $gRegBuffer 0
  System::Call 'advapi32::RegOpenKeyExW(p -2147483647, w "$gRegPath", i 0, i 1, *p .r0) i .r1'
  StrCmp $1 0 0 rr_done
  StrCpy $gRegKeyHandle $0
  StrCpy $gRegBufferSize $gRegValueSize
  StrCmp $gRegType 1 rr_add_terminator
  StrCmp $gRegType 2 rr_add_terminator
  Goto rr_allocate
rr_add_terminator:
  IntCmp $gRegValueSize 2046 rr_string_bounded rr_string_bounded rr_close
rr_string_bounded:
  ; Keep a terminating WCHAR in our buffer even when registry data is malformed.
  IntOp $gRegBufferSize $gRegBufferSize + 2
rr_allocate:
  System::Alloc $gRegBufferSize
  Pop $gRegBuffer
  StrCmp $gRegBuffer 0 rr_close
  System::Call 'ntdll::RtlZeroMemory(p $gRegBuffer, p $gRegBufferSize)'
  System::Call 'advapi32::RegQueryValueExW(p $gRegKeyHandle, w "$gRegName", p 0, *i .r2, p $gRegBuffer, *i $gRegBufferSize .r3) i .r1'
  StrCmp $1 0 0 rr_free
  StrCmp $2 $gRegType 0 rr_free
  StrCmp $3 $gRegValueSize 0 rr_free
  StrCmp $gRegType 4 rr_dword
  StrCpy $gRunEmbeddedNul 0
  StrCmp $gRegType 1 rr_check_string
  StrCmp $gRegType 2 rr_check_string
  Goto rr_copy_string
rr_check_string:
  Call ${PREFIX}CheckRawString
rr_copy_string:
  System::Call 'kernel32::lstrcpyW(t .r4, p $gRegBuffer) p .r5'
  StrCpy $gRegData $4
  StrCpy $gRegState 1
  Goto rr_free
rr_dword:
  System::Call '*$gRegBuffer(i .r4)'
  IntFmt $gRegData "%u" $4
  StrCpy $gRegState 1
rr_free:
  System::Free $gRegBuffer
  StrCpy $gRegBuffer 0
rr_close:
  System::Call 'advapi32::RegCloseKey(p $gRegKeyHandle) i .r5'
  StrCpy $gRegKeyHandle 0
  StrCmp $5 0 rr_done
  StrCpy $gRegState 2
rr_done:
FunctionEnd
!macroend
!insertmacro DEFINE_READ_REG_RAW ""
!insertmacro DEFINE_READ_REG_RAW "un."

; Marks a malformed or embedded-NUL string as unsuitable for path ownership
; checks. The raw journal uses the separate byte reader and preserves it exactly.
!macro DEFINE_CHECK_RAW_STRING PREFIX
Function ${PREFIX}CheckRawString
  IntOp $8 $gRegValueSize % 2
  StrCmp $8 0 0 crs_invalid
  StrCpy $6 0
crs_loop:
  IntCmp $6 $gRegValueSize crs_done crs_read crs_read
crs_read:
  IntOp $gJournalPtr $gRegBuffer + $6
  System::Call '*$gJournalPtr(&i2 .r8)'
  StrCmp $8 0 0 crs_next
  IntOp $9 $6 + 2
  StrCmp $9 $gRegValueSize crs_done crs_invalid
crs_next:
  IntOp $6 $6 + 2
  Goto crs_loop
crs_invalid:
  StrCpy $gRunEmbeddedNul 1
crs_done:
FunctionEnd
!macroend
!insertmacro DEFINE_CHECK_RAW_STRING ""
!insertmacro DEFINE_CHECK_RAW_STRING "un."

; The registered InstallLocation (gRegData). A non-string or malformed value is UNKNOWN.
!macro DEFINE_READ_INSTALL_LOCATION PREFIX
Function ${PREFIX}ReadInstallLocation
  StrCpy $gRegData ""
  StrCpy $gRegPath "${UNINSTALL_KEY}"
  StrCpy $gRegName "InstallLocation"
  Call ${PREFIX}RegValueState
  StrCmp $gRegState 1 0 done
  StrCmp $gRegType 1 read
  StrCmp $gRegType 2 read
  StrCpy $gRegState 2
  Return
read:
  Call ${PREFIX}ReadRegRaw
  StrCmp $gRunEmbeddedNul 1 0 done
  StrCpy $gRegState 2
done:
FunctionEnd
!macroend
!insertmacro DEFINE_READ_INSTALL_LOCATION ""
!insertmacro DEFINE_READ_INSTALL_LOCATION "un."
; --- previous registration snapshot -----------------------------------------
; Read exact registry bytes into gRegBuffer. Supports the registry types that
; the transaction journal can restore. The per-value cap is 64 KiB.
Function ReadRegRawBytes
  StrCpy $gRegState 2
  StrCpy $gRegKeyHandle 0
  StrCpy $gRegBuffer 0
  StrCmp $gRegValueSize 0 bytes_zero_length
  IntCmp $gRegValueSize 65536 bytes_length_ok bytes_length_ok bytes_done
bytes_zero_length:
  StrCpy $gRegBufferSize 1
  Goto bytes_validate_type
bytes_length_ok:
  StrCpy $gRegBufferSize $gRegValueSize
bytes_validate_type:
  StrCmp $gRegType 1 bytes_string_type
  StrCmp $gRegType 2 bytes_string_type
  StrCmp $gRegType 3 bytes_valid_type
  StrCmp $gRegType 4 bytes_dword_type
  StrCmp $gRegType 7 bytes_string_type
  StrCmp $gRegType 11 bytes_qword_type
  Goto bytes_done
bytes_string_type:
  IntOp $4 $gRegValueSize % 2
  StrCmp $4 0 bytes_valid_type bytes_done
bytes_dword_type:
  StrCmp $gRegValueSize 4 bytes_valid_type bytes_done
bytes_qword_type:
  StrCmp $gRegValueSize 8 bytes_valid_type bytes_done
bytes_valid_type:
  System::Call 'advapi32::RegOpenKeyExW(p -2147483647, w "$gRegPath", i 0, i 1, *p .r0) i .r1'
  StrCmp $1 0 0 bytes_done
  StrCpy $gRegKeyHandle $0
  System::Alloc $gRegBufferSize
  Pop $gRegBuffer
  StrCmp $gRegBuffer 0 bytes_close_key
  System::Call 'ntdll::RtlZeroMemory(p $gRegBuffer, p $gRegBufferSize)'
  System::Call 'advapi32::RegQueryValueExW(p $gRegKeyHandle, w "$gRegName", p 0, *i .r2, p $gRegBuffer, *i $gRegValueSize .r3) i .r1'
  StrCmp $1 0 0 bytes_close_key
  StrCmp $2 $gRegType 0 bytes_close_key
  StrCmp $3 $gRegValueSize 0 bytes_close_key
  StrCpy $gRegState 1
  ; The buffer is kept for the caller, which frees it after use.
bytes_close_key:
  StrCmp $gRegKeyHandle 0 bytes_done
  System::Call 'advapi32::RegCloseKey(p $gRegKeyHandle) i .r5'
  StrCpy $gRegKeyHandle 0
  StrCmp $5 0 bytes_done
  StrCpy $gRegState 2
bytes_done:
FunctionEnd

Function SnapshotRegValue
  StrCpy $gTxOk 0
  StrCpy $gJournalState 0
  StrCpy $gJournalRegType 0
  StrCpy $gJournalRegSize 0
  StrCpy $gRegPath "${UNINSTALL_KEY}"
  Call RegValueState
  StrCmp $gRegState 2 snapshot_value_done
  StrCmp $gRegState 0 snapshot_value_header
  Call ReadRegRawBytes
  StrCmp $gRegState 1 0 snapshot_value_done
  StrCpy $gJournalState 1
  StrCpy $gJournalRegType $gRegType
  StrCpy $gJournalRegSize $gRegValueSize
snapshot_value_header:
  StrCpy $gJournalValue $gJournalIndex
  Call JournalWriteU32
  StrCmp $gJournalIoOk 1 0 snapshot_value_free
  StrCpy $gJournalValue $gJournalState
  Call JournalWriteU32
  StrCmp $gJournalIoOk 1 0 snapshot_value_free
  StrCpy $gJournalValue $gJournalRegType
  Call JournalWriteU32
  StrCmp $gJournalIoOk 1 0 snapshot_value_free
  StrCpy $gJournalValue $gJournalRegSize
  Call JournalWriteU32
  StrCmp $gJournalIoOk 1 0 snapshot_value_free
  StrCmp $gJournalState 0 snapshot_value_success
  StrCmp $gJournalRegSize 0 snapshot_value_success
  System::Call 'kernel32::WriteFile(p $gSnapHandle, p $gRegBuffer, i $gJournalRegSize, *i .r0, p 0) i .r1 ?e'
  Pop $gWinError
  StrCmp $1 0 snapshot_value_free
  StrCmp $0 $gJournalRegSize 0 snapshot_value_free
snapshot_value_success:
  StrCpy $gTxOk 1
snapshot_value_free:
  StrCmp $gRegBuffer 0 snapshot_value_done
  System::Free $gRegBuffer
  StrCpy $gRegBuffer 0
snapshot_value_done:
FunctionEnd

Function RestoreRegValue
  StrCpy $gTxOk 0
  StrCpy $gRegPath "${UNINSTALL_KEY}"
  Call RegValueState
  StrCmp $gRegState 2 restore_value_done
  StrCmp $gJournalState 0 restore_value_absent
  StrCmp $gRegState 1 restore_value_compare
  Goto restore_value_write
restore_value_compare:
  StrCmp $gRegType $gJournalRegType 0 restore_value_write
  StrCmp $gRegValueSize $gJournalRegSize 0 restore_value_write
  Call ReadRegRawBytes
  StrCmp $gRegState 1 0 restore_value_free
  StrCmp $gJournalRegSize 0 restore_value_identical
  System::Call 'ntdll::RtlCompareMemory(p $gRegBuffer, p $gJournalDataPointer, p $gJournalRegSize) p .r0'
  StrCmp $0 $gJournalRegSize restore_value_identical
  System::Free $gRegBuffer
  StrCpy $gRegBuffer 0
  Goto restore_value_write
restore_value_identical:
  StrCpy $gTxOk 1
  Goto restore_value_free
restore_value_absent:
  StrCmp $gRegState 0 restore_value_success
  ClearErrors
  DeleteRegValue HKCU "${UNINSTALL_KEY}" "$gRegName"
  IfErrors restore_value_done
  Call RegValueState
  StrCmp $gRegState 0 restore_value_success
  Goto restore_value_done
restore_value_write:
  System::Call 'advapi32::RegCreateKeyExW(p -2147483647, w "${UNINSTALL_KEY}", i 0, p 0, i 0, i 2, p 0, *p .r0, *i .r1) i .r2'
  StrCmp $2 0 0 restore_value_done
  StrCpy $gRegKeyHandle $0
  System::Call 'advapi32::RegSetValueExW(p $gRegKeyHandle, w "$gRegName", i 0, i $gJournalRegType, p $gJournalDataPointer, i $gJournalRegSize) i .r3'
  System::Call 'advapi32::RegCloseKey(p $gRegKeyHandle) i .r4'
  StrCpy $gRegKeyHandle 0
  StrCmp $3 0 0 restore_value_done
  StrCmp $4 0 0 restore_value_done
  Call RegValueState
  StrCmp $gRegState 1 0 restore_value_done
  StrCmp $gRegType $gJournalRegType 0 restore_value_done
  StrCmp $gRegValueSize $gJournalRegSize 0 restore_value_done
  Call ReadRegRawBytes
  StrCmp $gRegState 1 0 restore_value_free
  StrCmp $gJournalRegSize 0 restore_value_success
  System::Call 'ntdll::RtlCompareMemory(p $gRegBuffer, p $gJournalDataPointer, p $gJournalRegSize) p .r0'
  StrCmp $0 $gJournalRegSize restore_value_success
  Goto restore_value_free
restore_value_success:
  StrCpy $gTxOk 1
restore_value_free:
  StrCmp $gRegBuffer 0 restore_value_done
  System::Free $gRegBuffer
  StrCpy $gRegBuffer 0
restore_value_done:
FunctionEnd

!macro REG_VALUES FN
  StrCpy $gJournalIndex 1
  StrCpy $gRegName "DisplayName"
  Call ${FN}
  IntOp $gJournalIndex $gJournalIndex + 1
  StrCpy $gRegName "DisplayVersion"
  Call ${FN}
  IntOp $gJournalIndex $gJournalIndex + 1
  StrCpy $gRegName "Publisher"
  Call ${FN}
  IntOp $gJournalIndex $gJournalIndex + 1
  StrCpy $gRegName "InstallLocation"
  Call ${FN}
  IntOp $gJournalIndex $gJournalIndex + 1
  StrCpy $gRegName "DisplayIcon"
  Call ${FN}
  IntOp $gJournalIndex $gJournalIndex + 1
  StrCpy $gRegName "UninstallString"
  Call ${FN}
  IntOp $gJournalIndex $gJournalIndex + 1
  StrCpy $gRegName "QuietUninstallString"
  Call ${FN}
  IntOp $gJournalIndex $gJournalIndex + 1
  StrCpy $gRegName "NoModify"
  Call ${FN}
  IntOp $gJournalIndex $gJournalIndex + 1
  StrCpy $gRegName "NoRepair"
  Call ${FN}
  IntOp $gJournalIndex $gJournalIndex + 1
  StrCpy $gRegName "EstimatedSize"
  Call ${FN}
!macroend

; Binary journal: header, ten indexed records, exact raw registry bytes, CRC32,
; and a footer. Each value is capped at 64 KiB; malformed or oversized input
; fails closed before any registry mutation.
Function JournalWriteByte
  StrCpy $gJournalIoOk 0
  System::Alloc 1
  Pop $gJournalPtr
  StrCmp $gJournalPtr 0 journal_write_byte_done
  System::Call '*$gJournalPtr(&i1 $gJournalByte)'
  System::Call 'kernel32::WriteFile(p $gSnapHandle, p $gJournalPtr, i 1, *i .r0, p 0) i .r1'
  System::Free $gJournalPtr
  StrCpy $gJournalPtr 0
  StrCmp $1 0 journal_write_byte_done
  StrCmp $0 1 0 journal_write_byte_done
  StrCpy $gJournalIoOk 1
journal_write_byte_done:
FunctionEnd

Function JournalWriteU32
  StrCpy $gJournalIoOk 1
  StrCpy $gJournalLoops 4
journal_write_u32_loop:
  IntOp $gJournalByte $gJournalValue & 255
  Call JournalWriteByte
  StrCmp $gJournalIoOk 1 0 journal_write_u32_done
  IntOp $gJournalValue $gJournalValue >> 8
  IntOp $gJournalLoops $gJournalLoops - 1
  StrCmp $gJournalLoops 0 journal_write_u32_done
  Goto journal_write_u32_loop
journal_write_u32_done:
FunctionEnd

Function JournalReadByteAt
  StrCpy $gJournalIoOk 0
  IntOp $0 $gJournalOffset + 1
  IntCmp $0 $gJournalSize journal_read_byte_range_ok journal_read_byte_range_ok journal_read_byte_done
journal_read_byte_range_ok:
  IntOp $gJournalPtr $gJournalBuffer + $gJournalOffset
  System::Call '*$gJournalPtr(&i1 .r0)'
  StrCpy $gJournalValue $0
  IntOp $gJournalOffset $gJournalOffset + 1
  StrCpy $gJournalIoOk 1
journal_read_byte_done:
FunctionEnd

Function JournalReadU32At
  StrCpy $gJournalIoOk 0
  IntOp $0 $gJournalOffset + 4
  IntCmp $0 $gJournalSize journal_read_u32_range_ok journal_read_u32_range_ok journal_read_u32_done
journal_read_u32_range_ok:
  IntOp $gJournalPtr $gJournalBuffer + $gJournalOffset
  System::Call '*$gJournalPtr(&i4 .r0)'
  StrCpy $gJournalValue $0
  IntOp $gJournalOffset $gJournalOffset + 4
  StrCpy $gJournalIoOk 1
journal_read_u32_done:
FunctionEnd

!macro JOURNAL_CHECK_BYTE BYTE FAIL
  Call JournalReadByteAt
  StrCmp $gJournalIoOk 1 0 ${FAIL}
  StrCmp $gJournalValue ${BYTE} 0 ${FAIL}
!macroend

Function JournalLoad
  StrCpy $gTxOk 0
  StrCmp $gJournalBuffer 0 journal_load_open
  System::Free $gJournalBuffer
  StrCpy $gJournalBuffer 0
journal_load_open:
  System::Call 'kernel32::CreateFileW(w "$gJournalPath", i 0x80000000, i 1, p 0, i 3, i 0x80, p 0) p .r0 ?e'
  Pop $gWinError
  StrCmp $0 -1 journal_load_done
  StrCpy $gSnapHandle $0
  StrCpy $gSnapOpen 1
  System::Call 'kernel32::GetFileSize(p $gSnapHandle, p 0) i .r0 ?e'
  Pop $gWinError
  StrCmp $0 -1 journal_load_close
  IntCmp $0 700000 journal_load_size_ok journal_load_size_ok journal_load_close
journal_load_size_ok:
  StrCpy $gJournalSize $0
  IntCmp $gJournalSize 0 journal_load_close journal_load_close journal_load_allocate
journal_load_allocate:
  System::Alloc $gJournalSize
  Pop $gJournalBuffer
  StrCmp $gJournalBuffer 0 journal_load_close
  System::Call 'kernel32::ReadFile(p $gSnapHandle, p $gJournalBuffer, i $gJournalSize, *i .r1, p 0) i .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 journal_load_free
  StrCmp $1 $gJournalSize 0 journal_load_free
  StrCpy $gTxOk 1
  Goto journal_load_close
journal_load_free:
  System::Free $gJournalBuffer
  StrCpy $gJournalBuffer 0
journal_load_close:
  System::Call 'kernel32::CloseHandle(p $gSnapHandle) i .r0'
  StrCpy $gSnapOpen 0
journal_load_done:
FunctionEnd

Function JournalValidateType
  StrCpy $gJournalIoOk 0
  IntCmp $gJournalRegSize 65536 journal_validate_size_ok journal_validate_size_ok journal_validate_type_done
journal_validate_size_ok:
  StrCmp $gJournalRegType 1 journal_validate_string
  StrCmp $gJournalRegType 2 journal_validate_string
  StrCmp $gJournalRegType 3 journal_validate_type_ok
  StrCmp $gJournalRegType 4 journal_validate_dword
  StrCmp $gJournalRegType 7 journal_validate_string
  StrCmp $gJournalRegType 11 journal_validate_qword
  Goto journal_validate_type_done
journal_validate_string:
  IntOp $0 $gJournalRegSize % 2
  StrCmp $0 0 journal_validate_type_ok journal_validate_type_done
journal_validate_dword:
  StrCmp $gJournalRegSize 4 journal_validate_type_ok journal_validate_type_done
journal_validate_qword:
  StrCmp $gJournalRegSize 8 journal_validate_type_ok journal_validate_type_done
journal_validate_type_ok:
  StrCpy $gJournalIoOk 1
journal_validate_type_done:
FunctionEnd

Function JournalValidate
  StrCpy $gTxOk 0
  IntCmp $gJournalSize 188 journal_validate_header journal_validate_done journal_validate_header
journal_validate_header:
  IntOp $gJournalDataLimit $gJournalSize - 8
  StrCpy $gJournalOffset 0
  !insertmacro JOURNAL_CHECK_BYTE 85 journal_validate_done
  !insertmacro JOURNAL_CHECK_BYTE 65 journal_validate_done
  !insertmacro JOURNAL_CHECK_BYTE 83 journal_validate_done
  !insertmacro JOURNAL_CHECK_BYTE 82 journal_validate_done
  !insertmacro JOURNAL_CHECK_BYTE 69 journal_validate_done
  !insertmacro JOURNAL_CHECK_BYTE 71 journal_validate_done
  !insertmacro JOURNAL_CHECK_BYTE 48 journal_validate_done
  !insertmacro JOURNAL_CHECK_BYTE 49 journal_validate_done
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_validate_done
  StrCmp $gJournalValue 1 0 journal_validate_done
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_validate_done
  StrCmp $gJournalValue 0 journal_validate_key_ok
  StrCmp $gJournalValue 1 journal_validate_key_ok
  Goto journal_validate_done
journal_validate_key_ok:
  StrCpy $gJournalKeyState $gJournalValue
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_validate_done
  StrCmp $gJournalValue 10 0 journal_validate_done
  StrCpy $gJournalIndex 1
journal_validate_record_loop:
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_validate_done
  StrCmp $gJournalValue $gJournalIndex 0 journal_validate_done
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_validate_done
  StrCmp $gJournalValue 0 journal_validate_record_absent
  StrCmp $gJournalValue 1 journal_validate_record_present
  Goto journal_validate_done
journal_validate_record_absent:
  StrCpy $gJournalState 0
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_validate_done
  StrCmp $gJournalValue 0 0 journal_validate_done
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_validate_done
  StrCmp $gJournalValue 0 0 journal_validate_done
  StrCpy $gJournalRegSize 0
  Goto journal_validate_record_bounds
journal_validate_record_present:
  StrCpy $gJournalState 1
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_validate_done
  StrCpy $gJournalRegType $gJournalValue
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_validate_done
  StrCpy $gJournalRegSize $gJournalValue
  Call JournalValidateType
  StrCmp $gJournalIoOk 1 0 journal_validate_done
journal_validate_record_bounds:
  IntOp $0 $gJournalOffset + $gJournalRegSize
  IntCmp $0 $gJournalDataLimit journal_validate_record_within journal_validate_record_within journal_validate_done
journal_validate_record_within:
  StrCpy $gJournalOffset $0
  IntOp $gJournalIndex $gJournalIndex + 1
  IntCmp $gJournalIndex 11 journal_validate_footer journal_validate_record_loop journal_validate_done
journal_validate_footer:
  StrCmp $gJournalOffset $gJournalDataLimit 0 journal_validate_done
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_validate_done
  StrCpy $gJournalCrc $gJournalValue
  !insertmacro JOURNAL_CHECK_BYTE 85 journal_validate_done
  !insertmacro JOURNAL_CHECK_BYTE 69 journal_validate_done
  !insertmacro JOURNAL_CHECK_BYTE 78 journal_validate_done
  !insertmacro JOURNAL_CHECK_BYTE 68 journal_validate_done
  StrCmp $gJournalOffset $gJournalSize 0 journal_validate_done
  System::Call 'ntdll::RtlComputeCrc32(i 0, p $gJournalBuffer, i $gJournalDataLimit) i .r0'
  StrCmp $0 $gJournalCrc 0 journal_validate_done
  StrCpy $gTxOk 1
journal_validate_done:
FunctionEnd

Function JournalSetName
  StrCpy $gTxOk 1
  StrCmp $gJournalIndex 1 journal_name_1
  StrCmp $gJournalIndex 2 journal_name_2
  StrCmp $gJournalIndex 3 journal_name_3
  StrCmp $gJournalIndex 4 journal_name_4
  StrCmp $gJournalIndex 5 journal_name_5
  StrCmp $gJournalIndex 6 journal_name_6
  StrCmp $gJournalIndex 7 journal_name_7
  StrCmp $gJournalIndex 8 journal_name_8
  StrCmp $gJournalIndex 9 journal_name_9
  StrCmp $gJournalIndex 10 journal_name_10
  StrCpy $gTxOk 0
  Return
journal_name_1:
  StrCpy $gRegName "DisplayName"
  Return
journal_name_2:
  StrCpy $gRegName "DisplayVersion"
  Return
journal_name_3:
  StrCpy $gRegName "Publisher"
  Return
journal_name_4:
  StrCpy $gRegName "InstallLocation"
  Return
journal_name_5:
  StrCpy $gRegName "DisplayIcon"
  Return
journal_name_6:
  StrCpy $gRegName "UninstallString"
  Return
journal_name_7:
  StrCpy $gRegName "QuietUninstallString"
  Return
journal_name_8:
  StrCpy $gRegName "NoModify"
  Return
journal_name_9:
  StrCpy $gRegName "NoRepair"
  Return
journal_name_10:
  StrCpy $gRegName "EstimatedSize"
FunctionEnd

Function JournalVerifyCurrent
  StrCpy $gTxOk 1
  StrCpy $gJournalOffset 20
  StrCpy $gJournalIndex 1
journal_verify_loop:
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_verify_fail
  StrCmp $gJournalValue $gJournalIndex 0 journal_verify_fail
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_verify_fail
  StrCpy $gJournalState $gJournalValue
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_verify_fail
  StrCpy $gJournalRegType $gJournalValue
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 journal_verify_fail
  StrCpy $gJournalRegSize $gJournalValue
  StrCpy $gJournalDataPointer $gJournalBuffer
  IntOp $gJournalDataPointer $gJournalDataPointer + $gJournalOffset
  Call JournalSetName
  StrCmp $gTxOk 1 0 journal_verify_fail
  StrCpy $gRegPath "${UNINSTALL_KEY}"
  Call RegValueState
  StrCmp $gRegState 2 journal_verify_fail
  StrCmp $gRegState $gJournalState 0 journal_verify_fail
  StrCmp $gJournalState 0 journal_verify_next
  StrCmp $gRegType $gJournalRegType 0 journal_verify_fail
  StrCmp $gRegValueSize $gJournalRegSize 0 journal_verify_fail
  Call ReadRegRawBytes
  StrCmp $gRegState 1 0 journal_verify_value_failed
  StrCmp $gJournalRegSize 0 journal_verify_match
  System::Call 'ntdll::RtlCompareMemory(p $gRegBuffer, p $gJournalDataPointer, p $gJournalRegSize) p .r0'
  StrCmp $0 $gJournalRegSize journal_verify_match journal_verify_value_failed
journal_verify_match:
  StrCpy $gTxOk 1
  Goto journal_verify_free
journal_verify_value_failed:
  StrCpy $gTxOk 0
journal_verify_free:
  StrCmp $gRegBuffer 0 journal_verify_next
  System::Free $gRegBuffer
  StrCpy $gRegBuffer 0
  StrCmp $gTxOk 1 0 journal_verify_fail
journal_verify_next:
  IntOp $gJournalOffset $gJournalOffset + $gJournalRegSize
  IntOp $gJournalIndex $gJournalIndex + 1
  IntCmp $gJournalIndex 11 journal_verify_done journal_verify_loop journal_verify_fail
journal_verify_done:
  StrCmp $gJournalOffset $gJournalDataLimit 0 journal_verify_fail
  StrCpy $gTxOk 1
  Return
journal_verify_fail:
  StrCpy $gTxOk 0
FunctionEnd

; Writes the complete snapshot to a temporary binary file, checks its CRC and
; verifies each saved value against a fresh exact-byte registry read before the
; journal is atomically promoted.
Function TxSnapshotRegistry
  StrCpy $gTxOk 0
  StrCpy $gSnapOpen 0
  StrCpy $gJournalPath "$gStageDir\reg.snapshot.tmp"
  Delete "$gJournalPath"
  System::Call 'kernel32::CreateFileW(w "$gJournalPath", i 0x40000000, i 0, p 0, i 2, i 0x80, p 0) p .r0 ?e'
  Pop $gWinError
  StrCmp $0 -1 snapshot_failed
  StrCpy $gSnapHandle $0
  StrCpy $gSnapOpen 1
  StrCpy $gRegPath "${UNINSTALL_KEY}"
  Call RegKeyState
  StrCmp $gRegState 2 snapshot_failed
  StrCpy $gJournalKeyState $gRegState
  StrCpy $gTxOk 1
  StrCpy $gJournalByte 85
  Call JournalWriteByte
  StrCpy $gJournalByte 65
  Call JournalWriteByte
  StrCpy $gJournalByte 83
  Call JournalWriteByte
  StrCpy $gJournalByte 82
  Call JournalWriteByte
  StrCpy $gJournalByte 69
  Call JournalWriteByte
  StrCpy $gJournalByte 71
  Call JournalWriteByte
  StrCpy $gJournalByte 48
  Call JournalWriteByte
  StrCpy $gJournalByte 49
  Call JournalWriteByte
  StrCmp $gJournalIoOk 1 0 snapshot_failed
  StrCpy $gJournalValue 1
  Call JournalWriteU32
  StrCmp $gJournalIoOk 1 0 snapshot_failed
  StrCpy $gJournalValue $gJournalKeyState
  Call JournalWriteU32
  StrCmp $gJournalIoOk 1 0 snapshot_failed
  StrCpy $gJournalValue 10
  Call JournalWriteU32
  StrCmp $gJournalIoOk 1 0 snapshot_failed
  !insertmacro REG_VALUES SnapshotRegValue
  StrCmp $gTxOk 1 0 snapshot_failed
  System::Call 'kernel32::FlushFileBuffers(p $gSnapHandle) i .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 snapshot_failed
  System::Call 'kernel32::CloseHandle(p $gSnapHandle) i .r0'
  StrCpy $gSnapOpen 0
  Call JournalLoad
  StrCmp $gTxOk 1 0 snapshot_failed
  System::Call 'ntdll::RtlComputeCrc32(i 0, p $gJournalBuffer, i $gJournalSize) i .r0'
  StrCpy $gJournalValue $0
  System::Alloc 8
  Pop $gJournalPtr
  StrCmp $gJournalPtr 0 snapshot_failed
  System::Call '*$gJournalPtr(&i4 $gJournalValue)'
  IntOp $0 $gJournalPtr + 4
  System::Call '*$0(&i1 85)'
  IntOp $0 $0 + 1
  System::Call '*$0(&i1 69)'
  IntOp $0 $0 + 1
  System::Call '*$0(&i1 78)'
  IntOp $0 $0 + 1
  System::Call '*$0(&i1 68)'
  System::Call 'kernel32::CreateFileW(w "$gJournalPath", i 0x40000000, i 0, p 0, i 3, i 0x80, p 0) p .r0 ?e'
  Pop $gWinError
  StrCmp $0 -1 snapshot_append_failed
  StrCpy $gJournalHandle $0
  System::Call 'kernel32::SetFilePointer(p $gJournalHandle, i 0, p 0, i 2) i .r1 ?e'
  Pop $gWinError
  StrCmp $1 -1 snapshot_append_handle_failed
  System::Call 'kernel32::WriteFile(p $gJournalHandle, p $gJournalPtr, i 8, *i .r1, p 0) i .r2 ?e'
  Pop $gWinError
  StrCmp $2 0 snapshot_append_handle_failed
  StrCmp $1 8 0 snapshot_append_handle_failed
  System::Call 'kernel32::FlushFileBuffers(p $gJournalHandle) i .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 snapshot_append_handle_failed
  System::Call 'kernel32::CloseHandle(p $gJournalHandle) i .r0'
  StrCpy $gJournalHandle 0
  System::Free $gJournalPtr
  StrCpy $gJournalPtr 0
  Goto snapshot_append_done
snapshot_append_handle_failed:
  System::Call 'kernel32::CloseHandle(p $gJournalHandle) i .r0'
  StrCpy $gJournalHandle 0
snapshot_append_failed:
  StrCmp $gJournalPtr 0 +2
  System::Free $gJournalPtr
  StrCpy $gJournalPtr 0
  Goto snapshot_failed
snapshot_append_done:
  Call JournalLoad
  StrCmp $gTxOk 1 0 snapshot_failed
  Call JournalValidate
  StrCmp $gTxOk 1 0 snapshot_failed
  Call JournalVerifyCurrent
  StrCmp $gTxOk 1 0 snapshot_failed
  System::Call 'kernel32::MoveFileExW(w "$gJournalPath", w "$gStageDir\reg.snapshot", i 9) i .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 snapshot_failed
  StrCpy $gTxOk 1
  Return
snapshot_failed:
  StrCmp $gSnapOpen 1 0 snapshot_free
  System::Call 'kernel32::CloseHandle(p $gSnapHandle) i .r0'
  StrCpy $gSnapOpen 0
snapshot_free:
  StrCmp $gJournalBuffer 0 snapshot_done
  System::Free $gJournalBuffer
  StrCpy $gJournalBuffer 0
snapshot_done:
  StrCpy $gTxOk 0
FunctionEnd

Function RegKeyContents
  ; Output: gRegState = 0 empty, 1 has foreign values/subkeys, 2 unknown.
  StrCpy $gRegState 2
  StrCpy $gRegKeyHandle 0
  System::Call 'advapi32::RegOpenKeyExW(p -2147483647, w "$gRegPath", i 0, i 0x20019, *p .r0) i .r1'
  StrCmp $1 0 0 reg_contents_done
  StrCpy $gRegKeyHandle $0
  System::Call 'advapi32::RegQueryInfoKeyW(p $gRegKeyHandle, p 0, p 0, p 0, *i .r1, p 0, p 0, *i .r2, p 0, p 0, p 0, p 0) i .r3'
  StrCmp $3 0 0 reg_contents_close
  StrCmp $1 0 0 reg_contents_nonempty
  StrCmp $2 0 0 reg_contents_nonempty
  StrCpy $gRegState 0
  Goto reg_contents_close
reg_contents_nonempty:
  StrCpy $gRegState 1
reg_contents_close:
  System::Call 'advapi32::RegCloseKey(p $gRegKeyHandle) i .r4'
  StrCpy $gRegKeyHandle 0
  StrCmp $4 0 reg_contents_done
  StrCpy $gRegState 2
reg_contents_done:
FunctionEnd
; Restores the registration captured before this transaction touched it.
Function TxRestoreRegistry
  StrCpy $gTxOk 1
  IfFileExists "$gStageDir\reg.snapshot" 0 restore_registry_done
  StrCpy $gJournalPath "$gStageDir\reg.snapshot"
  Call JournalLoad
  StrCmp $gTxOk 1 0 restore_registry_failed
  Call JournalValidate
  StrCmp $gTxOk 1 0 restore_registry_failed
  StrCpy $gJournalOffset 20
  StrCpy $gJournalIndex 1
restore_registry_loop:
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 restore_registry_failed
  StrCmp $gJournalValue $gJournalIndex 0 restore_registry_failed
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 restore_registry_failed
  StrCpy $gJournalState $gJournalValue
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 restore_registry_failed
  StrCpy $gJournalRegType $gJournalValue
  Call JournalReadU32At
  StrCmp $gJournalIoOk 1 0 restore_registry_failed
  StrCpy $gJournalRegSize $gJournalValue
  StrCpy $gJournalDataPointer $gJournalBuffer
  IntOp $gJournalDataPointer $gJournalDataPointer + $gJournalOffset
  Call JournalSetName
  StrCmp $gTxOk 1 0 restore_registry_failed
  Call RestoreRegValue
  StrCmp $gTxOk 1 0 restore_registry_failed
  IntOp $gJournalOffset $gJournalOffset + $gJournalRegSize
  IntOp $gJournalIndex $gJournalIndex + 1
  IntCmp $gJournalIndex 11 restore_registry_records_done restore_registry_loop restore_registry_failed
restore_registry_records_done:
  StrCmp $gJournalOffset $gJournalDataLimit 0 restore_registry_failed
  StrCmp $gJournalKeyState 0 restore_registry_key_was_absent restore_registry_verify
restore_registry_key_was_absent:
  ; Restore only owned names. Keep any foreign value or subkey that appeared
  ; during the transaction, and retain the journal if the empty key cannot go.
  StrCpy $gRegPath "${UNINSTALL_KEY}"
  Call RegKeyState
  StrCmp $gRegState 2 restore_registry_failed
  StrCmp $gRegState 0 restore_registry_verify
  Call RegKeyContents
  StrCmp $gRegState 2 restore_registry_failed
  StrCmp $gRegState 1 restore_registry_foreign
  System::Call 'advapi32::RegDeleteKeyW(p -2147483647, w "${UNINSTALL_KEY}") i .r0'
  StrCmp $0 0 0 restore_registry_failed
  Call RegKeyState
  StrCmp $gRegState 0 restore_registry_verify
  Goto restore_registry_failed
restore_registry_foreign:
  StrCpy $gFatalMessage "Невідомі значення або підрозділи реєстру збережено; відкат потребує повторення."
  Goto restore_registry_failed
restore_registry_verify:
  Call JournalVerifyCurrent
  StrCmp $gTxOk 1 0 restore_registry_failed
  Goto restore_registry_done
restore_registry_failed:
  StrCpy $gTxOk 0
restore_registry_done:
  StrCmp $gJournalBuffer 0 +2
  System::Free $gJournalBuffer
  StrCpy $gJournalBuffer 0
FunctionEnd

Function WriteRegistration
  StrCpy $gTxOk 0
  ClearErrors
  WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "${APP_NAME}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\${APP_EXE}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  ; Stock NSIS self-copy mode: the uninstaller runs from %TEMP% and can remove itself and the directory.
  WriteRegStr HKCU "${UNINSTALL_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
  ; Size in KB of the files directly in the install directory (not the stage subdirectory).
  ${GetSize} "$INSTDIR" "/S=0K /G=0" $0 $1 $2
  IfErrors write_registration_done
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "EstimatedSize" $0
  IfErrors write_registration_done
  StrCpy $gTxOk 1
write_registration_done:
FunctionEnd

; --- per-file steps ---------------------------------------------------------
; Copies gCopySrc to gCopyTmp, proves the copy byte-identical, then moves it to
; gCopyDst, so gCopyDst never holds an unverified copy. gTxOk is 1 only on success.
Function CopyVerified
  StrCpy $gTxOk 0
  Delete "$gCopyTmp"
  System::Call 'kernel32::CopyFileW(w "$gCopySrc", w "$gCopyTmp", i 0) i .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 copy_done
  StrCpy $gCmpA "$gCopySrc"
  StrCpy $gCmpB "$gCopyTmp"
  Call FilesIdentical
  StrCmp $gCmpResult ${ID_SAME} 0 copy_done
  System::Call 'kernel32::MoveFileExW(w "$gCopyTmp", w "$gCopyDst", i 9) i .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 copy_done
  StrCpy $gTxOk 1
copy_done:
FunctionEnd

; Verified backup of the installed file gName, if there is one.
Function TxBackupOne
  StrCpy $gTxOk 1
  IfFileExists "$INSTDIR\$gName" 0 backup_done
  StrCpy $gCopySrc "$INSTDIR\$gName"
  StrCpy $gCopyTmp "$gStageDir\$gName.bak.tmp"
  StrCpy $gCopyDst "$gStageDir\$gName.bak"
  Call CopyVerified
backup_done:
FunctionEnd

Function TxReplaceOne
  StrCpy $gTxOk 0
  ClearErrors
  FileOpen $0 "$gStageDir\$gName.replacing" w
  IfErrors replace_done
  FileClose $0
  System::Call 'kernel32::MoveFileExW(w "$gStageDir\$gName.new", w "$INSTDIR\$gName", i 9) i .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 replace_failed
  StrCpy $gTxOk 1
  Return
replace_failed:
  ; The move did not happen (fail-closed), so there is nothing to undo for this file.
  Delete "$gStageDir\$gName.replacing"
replace_done:
FunctionEnd

; Acts only when <name>.replacing exists. With a verified backup the previous
; file is moved back; without one the file did not exist before, so remove it.
; Failures are accumulated in gRollbackOk; every file is always attempted.
Function TxRollbackOne
  IfFileExists "$gStageDir\$gName.replacing" 0 rollback_one_done
  IfFileExists "$gStageDir\$gName.bak" rollback_restore 0
  Delete "$INSTDIR\$gName"
  IfFileExists "$INSTDIR\$gName" rollback_one_failed rollback_one_done
rollback_restore:
  System::Call 'kernel32::MoveFileExW(w "$gStageDir\$gName.bak", w "$INSTDIR\$gName", i 9) i .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 rollback_one_failed
  IfFileExists "$INSTDIR\$gName" rollback_one_done rollback_one_failed
rollback_one_failed:
  StrCpy $gRollbackOk 0
rollback_one_done:
FunctionEnd

Function TxRollback
  StrCpy $gRollbackOk 1
  !insertmacro PAYLOAD_ALL TxRollbackOne
  IfFileExists "$gStageDir\lnk.replacing" 0 rollback_smdir
  IfFileExists "$gStageDir\lnk.bak" rollback_restore_lnk 0
  Delete "${SM_DIR}\UaSwitch.lnk"
  IfFileExists "${SM_DIR}\UaSwitch.lnk" 0 rollback_smdir
  StrCpy $gRollbackOk 0
  Goto rollback_smdir
rollback_restore_lnk:
  ; Keep the original lnk.bak until the restored shortcut has been verified.
  StrCpy $gCopySrc "$gStageDir\lnk.bak"
  StrCpy $gCopyTmp "$gStageDir\lnk.restore.tmp"
  StrCpy $gCopyDst "${SM_DIR}\UaSwitch.lnk"
  Call CopyVerified
  StrCmp $gTxOk 1 0 rollback_lnk_failed
  StrCpy $gCmpA "$gStageDir\lnk.bak"
  StrCpy $gCmpB "${SM_DIR}\UaSwitch.lnk"
  Call FilesIdentical
  StrCmp $gCmpResult ${ID_SAME} rollback_smdir
rollback_lnk_failed:
  StrCpy $gRollbackOk 0
rollback_smdir:
  IfFileExists "$gStageDir\smdir.created" 0 rollback_registry
  RMDir "${SM_DIR}"
rollback_registry:
  Call TxRestoreRegistry
  StrCmp $gTxOk 1 +2
  StrCpy $gRollbackOk 0
FunctionEnd

; Called under the installer mutex with no installed instance running.
Function TxRecover
  StrCpy $gTxOk 1
  StrCpy $gStageDir "$INSTDIR\${STAGE_NAME}"
  IfFileExists "$gStageDir\*.*" 0 recover_done
  DetailPrint "Знайдено незавершену інсталяцію; виконується відновлення."
  IfFileExists "$gStageDir\tx.committed" recover_cleanup
  Call TxRollback
  StrCmp $gRollbackOk 1 recover_cleanup
  StrCpy $gTxOk 0
  StrCpy $gFatalMessage "Не вдалося повністю відновити попередній стан після незавершеної інсталяції. Журнал збережено в $gStageDir; повторіть інсталяцію."
  Return
recover_cleanup:
  Call CleanupStage
  IfFileExists "$gStageDir\*.*" 0 recover_done
  StrCpy $gTxOk 0
  StrCpy $gFatalMessage "Журнал інсталяції містить невідомі файли й не може бути видалений: $gStageDir. Нічого не змінено."
recover_done:
FunctionEnd

; Refuses unknown contents of an unregistered target directory.
Function CheckInstallDirectory
  StrCpy $gTxOk 1
  Call ReadInstallLocation
  StrCmp $gRegState 2 check_directory_unknown
  StrCmp $gRegState 1 0 check_directory_unregistered
  StrCmp $gRegData "$INSTDIR" check_directory_done
check_directory_unregistered:
  IfFileExists "$INSTDIR\${APP_EXE}" 0 check_directory_scan
  StrCpy $gTxOk 0
  StrCpy $gFatalMessage "У цільовій теці є UaSwitch.exe без реєстрації. Файли не перезаписано."
  Return
check_directory_scan:
  IfFileExists "$INSTDIR\*.*" 0 check_directory_done
  FindFirst $0 $1 "$INSTDIR\*.*"
  StrCpy $6 $0
check_scan_loop:
  StrCmp $1 "" check_scan_end
  StrCmp $1 "." check_scan_next
  StrCmp $1 ".." check_scan_next
  StrCmp $1 "Uninstall.exe" check_uninstaller_owner
  StrCmp $1 "${STAGE_NAME}" check_scan_next
  FindClose $6
  StrCpy $gTxOk 0
  StrCpy $gFatalMessage "Цільова тека містить невідомі файли й не належить зареєстрованій інсталяції UaSwitch. Файли не змінено."
  Return
check_uninstaller_owner:
  StrCpy $gCmpA "$INSTDIR\Uninstall.exe"
  StrCpy $gCmpB "$gStageDir\Uninstall.exe.new"
  Call FilesIdentical
  StrCmp $gCmpResult ${ID_SAME} check_scan_next
  ; A nonidentical orphan has no trustworthy ownership proof; fail closed.
  FindClose $6
  StrCpy $gTxOk 0
  StrCpy $gFatalMessage "Uninstall.exe не вдалося підтвердити як деінсталятор UaSwitch цього або попереднього випуску. Файли не змінено."
  Return
check_scan_next:
  FindNext $6 $1
  Goto check_scan_loop
check_scan_end:
  FindClose $6
check_directory_done:
  Return
check_directory_unknown:
  StrCpy $gTxOk 0
  StrCpy $gFatalMessage "Не вдалося перевірити стан реєстрації. Ціль не змінено."
FunctionEnd

; The whole install transaction. gTxOk 1 on success; on failure the previous
; state is restored (gRollbackOk tells whether that worked) and gFatalMessage set.
Function TxInstall
  StrCpy $gTxOk 0
  StrCpy $gRollbackOk 1
  StrCpy $gInstallDirCreated 0
  StrCpy $gStageDir "$INSTDIR\${STAGE_NAME}"

  IfFileExists "$INSTDIR\*.*" +2 0
  StrCpy $gInstallDirCreated 1
  ClearErrors
  CreateDirectory "$INSTDIR"
  IfErrors tx_prepare_failed
  CreateDirectory "$gStageDir"
  IfErrors tx_prepare_failed
  StrCmp $gInstallDirCreated 1 0 tx_stage_ready
  ClearErrors
  FileOpen $0 "$gStageDir\instdir.created" w
  IfErrors tx_prepare_failed
  FileClose $0
  IfErrors tx_prepare_failed
tx_stage_ready:

  SetOutPath "$gStageDir"
  File /oname=${APP_EXE}.new "${SRC_DIR}\UaSwitch.exe"
  File /oname=README.txt.new "${SRC_DIR}\package\README.txt"
  File /oname=LICENSE.txt.new "${SRC_DIR}\package\LICENSE.txt"
  File /oname=THIRD-PARTY-NOTICES.txt.new "${SRC_DIR}\package\THIRD-PARTY-NOTICES.txt"
  WriteUninstaller "$gStageDir\Uninstall.exe.new"
  SetOutPath "$TEMP"
  Call ValidateStaged
  StrCmp $gTxOk 1 +3
  StrCpy $gFatalMessage "Staging-файли не пройшли перевірку. Нічого не змінено."
  Goto tx_prepare_failed

  Call CheckInstallDirectory
  StrCmp $gTxOk 1 +3
  StrCpy $gFatalMessage "Цільова тека містить файли невідомого походження. Нічого не змінено."
  Goto tx_prepare_failed

  ; Capture the previous state before touching anything.
  Call TxSnapshotRegistry
  StrCmp $gTxOk 1 +3
  StrCpy $gFatalMessage "Не вдалося зберегти попередню реєстрацію. Нічого не змінено."
  Goto tx_prepare_failed
  !insertmacro PAYLOAD_STOP TxBackupOne tx_backup_failed
  IfFileExists "${SM_DIR}\UaSwitch.lnk" 0 tx_create_shortcut
  StrCpy $gCopySrc "${SM_DIR}\UaSwitch.lnk"
  StrCpy $gCopyTmp "$gStageDir\lnk.bak.tmp"
  StrCpy $gCopyDst "$gStageDir\lnk.bak"
  Call CopyVerified
  StrCmp $gTxOk 1 tx_create_shortcut tx_backup_failed
tx_create_shortcut:
  ; CreateShortcut uses the current output directory as the shortcut's working directory.
  ClearErrors
  SetOutPath "$INSTDIR"
  CreateShortcut "$gStageDir\UaSwitch.lnk.new.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 SW_SHOWNORMAL "" "${APP_NAME}"
  IfErrors tx_shortcut_prepare_failed
  SetOutPath "$TEMP"
  IfFileExists "${SM_DIR}\*.*" +3 0
  FileOpen $0 "$gStageDir\smdir.created" w
  FileClose $0
  !insertmacro TEST_POINT "after_prepare" tx_fail

  ; Last guard: the installed image must not be running right before replacing.
  Call CheckInstalledImage
  StrCmp $gImageState 0 tx_process_clear
  StrCpy $gFatalMessage "${MSG_IMAGE_BUSY} Нічого не змінено."
  Goto tx_prepare_failed
tx_process_clear:
  !insertmacro TEST_POINT "after_image_check" tx_fail

  !insertmacro PAYLOAD_STOP TxReplaceOne tx_replace_failed
  !insertmacro TEST_POINT "after_replace" tx_fail

  ClearErrors
  CreateDirectory "${SM_DIR}"
  IfErrors tx_shortcut_failed
  ClearErrors
  FileOpen $0 "$gStageDir\lnk.replacing" w
  IfErrors tx_shortcut_failed
  FileClose $0
  System::Call 'kernel32::MoveFileExW(w "$gStageDir\UaSwitch.lnk.new.lnk", w "${SM_DIR}\UaSwitch.lnk", i 9) i .r0 ?e'
  Pop $gWinError
  StrCmp $0 0 tx_shortcut_failed
  !insertmacro TEST_POINT "after_shortcut" tx_fail

  Call WriteRegistration
  StrCmp $gTxOk 1 +3
  StrCpy $gFatalMessage "Не вдалося записати реєстрацію видалення. Виконано відкат."
  Goto tx_fail
  !insertmacro TEST_POINT "after_registry" tx_fail

  ; Commit point: from here a later run only cleans up.
  ClearErrors
  FileOpen $0 "$gStageDir\tx.committed" w
  IfErrors tx_commit_failed
  FileClose $0
  !insertmacro TEST_POINT "after_commit" tx_fail
  Call CleanupStage
  StrCpy $gTxOk 1
  Return

tx_backup_failed:
  StrCpy $gFatalMessage "Не вдалося створити перевірену резервну копію встановлених файлів. Нічого не змінено."
  Goto tx_prepare_failed
tx_shortcut_prepare_failed:
  StrCpy $gFatalMessage "Не вдалося підготувати ярлик у меню «Пуск». Нічого не змінено."
  Goto tx_prepare_failed
tx_replace_failed:
  StrCpy $gFatalMessage "Не вдалося замінити файл $gName (Win32 error $gWinError). Виконано відкат."
  Goto tx_fail
tx_shortcut_failed:
  StrCpy $gFatalMessage "Не вдалося створити ярлик у меню «Пуск». Виконано відкат."
  Goto tx_fail
tx_commit_failed:
  StrCpy $gFatalMessage "Не вдалося зафіксувати інсталяцію. Виконано відкат."
tx_fail:
  Call TxRollback
  StrCmp $gRollbackOk 1 tx_fail_clean
  StrCpy $gFatalMessage "$gFatalMessage ВІДКАТ НЕ ЗАВЕРШЕНО: журнал збережено в $gStageDir. Закрийте програми, що використовують файли, і повторіть інсталяцію: вона продовжить відновлення."
  StrCpy $gTxOk 0
  Return
tx_fail_clean:
  Call CleanupStage
  StrCpy $gTxOk 0
  Return
tx_prepare_failed:
  ; Nothing was replaced; just discard the stage.
  Call TxRollback
  StrCmp $gRollbackOk 1 +2
  StrCpy $gFatalMessage "$gFatalMessage ВІДКАТ НЕ ЗАВЕРШЕНО: журнал збережено в $gStageDir."
  StrCmp $gRollbackOk 1 0 +2
  Call CleanupStage
  StrCpy $gTxOk 0
FunctionEnd

; Uninstall: the registration key is removed only after every payload file is gone;
; Uninstall.exe is deleted last, so a failed run is always retryable.
Function un.DeletePayloadOne
  Delete "$INSTDIR\$gName"
  IfFileExists "$INSTDIR\$gName" 0 +2
  StrCpy $gTxOk 0
FunctionEnd

; Reads the Run value "UaSwitch". gRegState: 0 = nothing that could be ours (absent,
; or not a string of at most 1022 characters, or malformed), 1 = gRunCandidate holds
; the command without its surrounding quotes, 2 = unknown (read failed).
Function un.ReadRunValue
  StrCpy $gRunCandidate ""
  StrCpy $gRegPath "${RUN_KEY}"
  StrCpy $gRegName "UaSwitch"
  Call un.RegValueState
  StrCmp $gRegState 1 0 run_value_done
  StrCmp $gRegType 1 run_value_string
  StrCmp $gRegType 2 run_value_string
  Goto run_value_foreign
run_value_string:
  IntCmp $gRegValueSize 2046 run_value_read run_value_read run_value_foreign
run_value_read:
  Call un.ReadRegRaw
  StrCmp $gRegState 1 0 run_value_done
  StrCmp $gRunEmbeddedNul 1 run_value_foreign
  StrCpy $gRunCandidate $gRegData
  StrCpy $0 $gRunCandidate 1
  StrCmp $0 '"' 0 run_value_done
  StrCpy $gRunCandidate $gRunCandidate "" 1
  StrCpy $0 $gRunCandidate 1 -1
  StrCmp $0 '"' 0 run_value_done
  StrCpy $gRunCandidate $gRunCandidate -1
  Return
run_value_foreign:
  StrCpy $gRegState 0
run_value_done:
FunctionEnd

; Assumes locks are held and no installed instance is running.
Function un.RemoveInstallation
  StrCpy $gTxOk 0

  ; Inspect Run before deleting any payload. A denied or unsupported read is
  ; UNKNOWN, so the registered install remains intact and retryable.
  Call un.ReadRunValue
  StrCmp $gRegState 2 un_run_unknown

  ; Payload files (not Uninstall.exe). Any failure keeps the registration.
  StrCpy $gTxOk 1
  StrCpy $gName "${APP_EXE}"
  Call un.DeletePayloadOne
  StrCpy $gName "README.txt"
  Call un.DeletePayloadOne
  StrCpy $gName "LICENSE.txt"
  Call un.DeletePayloadOne
  StrCpy $gName "THIRD-PARTY-NOTICES.txt"
  Call un.DeletePayloadOne
  StrCmp $gTxOk 1 un_payload_removed
  StrCpy $gFatalMessage "Не вдалося видалити один із файлів програми. Реєстрацію та деінсталятор збережено; повторіть видалення."
  Return
un_payload_removed:

  ; Remove the Run value only when it still exactly identifies this install
  ; (StrCmp is case-insensitive). A foreign value is left untouched.
  Call un.ReadRunValue
  StrCmp $gRegState 2 un_run_delete_failed
  StrCmp $gRegState 1 0 un_run_cleanup_done
  StrCmp $gRunCandidate "$INSTDIR\${APP_EXE}" 0 un_run_cleanup_done
  ClearErrors
  DeleteRegValue HKCU "${RUN_KEY}" "UaSwitch"
  IfErrors un_run_delete_failed
  Call un.RegValueState
  StrCmp $gRegState 0 un_run_cleanup_done un_run_delete_failed
un_run_unknown:
  StrCpy $gTxOk 0
  StrCpy $gFatalMessage "Не вдалося перевірити значення автозапуску. Реєстрацію збережено; повторіть видалення."
  Return
un_run_delete_failed:
  StrCpy $gTxOk 0
  StrCpy $gFatalMessage "Не вдалося безпечно видалити значення автозапуску. Реєстрацію збережено; повторіть видалення."
  Return
un_run_cleanup_done:

  Delete "${SM_DIR}\UaSwitch.lnk"
  IfFileExists "${SM_DIR}\UaSwitch.lnk" 0 un_shortcut_removed
  StrCpy $gTxOk 0
  StrCpy $gFatalMessage "Не вдалося видалити ярлик. Реєстрацію та деінсталятор збережено; повторіть видалення."
  Return
un_shortcut_removed:

  ; Registration last, and verified.
  !insertmacro TEST_POINT "uninstall_before_registry" un_hook_fail
!ifdef TEST_HOOKS
  StrCmp $gTestFail "sim:regfail" un_registry_failed
  StrCmp $gTestFail "sim:regfail_corrupt" un_sim_regfail_corrupt
  Goto un_sim_regfail_done
un_sim_regfail_corrupt:
  ClearErrors
  FileOpen $0 "$INSTDIR\Uninstall.exe" w
  FileWrite $0 "corrupted"
  FileClose $0
  Goto un_registry_failed
un_sim_regfail_done:
!endif
  ClearErrors
  DeleteRegKey HKCU "${UNINSTALL_KEY}"
  IfErrors un_registry_failed
  StrCpy $gRegPath "${UNINSTALL_KEY}"
  Call un.RegKeyState
  StrCmp $gRegState 0 un_registry_gone
un_registry_failed:
  StrCpy $gTxOk 0
  StrCpy $gFatalMessage "Не вдалося видалити реєстрацію видалення. Деінсталятор збережено; повторіть видалення."
  Return

!ifdef TEST_HOOKS
un_hook_fail:
  StrCpy $gTxOk 0
  Return
!endif

un_registry_gone:
  RMDir "${SM_DIR}"
  ; Self-copy mode: this process runs from %TEMP%, so the original file can be removed.
  ; (With an explicit _?= the file is in use; the failed Delete is ignored on purpose.)
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  StrCpy $gTxOk 1
FunctionEnd
; ==== LIBRARY END ====

Name "${APP_NAME} ${APP_VERSION}"
!ifndef SETUP_OUTFILE
  !define SETUP_OUTFILE "..\out\UaSwitch-Setup-${APP_VERSION}.exe"
!endif
OutFile "${SETUP_OUTFILE}"
InstallDir "$LOCALAPPDATA\Programs\UaSwitch"
RequestExecutionLevel user
Caption "Встановлення ${APP_NAME} ${APP_VERSION}"
UninstallCaption "Видалення ${APP_NAME}"
BrandingText "${APP_NAME} ${APP_VERSION}"
ShowInstDetails show
ShowUnInstDetails show

VIProductVersion "${APP_FILE_VERSION}"
VIAddVersionKey /LANG=1058 "ProductName" "UaSwitch"
VIAddVersionKey /LANG=1058 "ProductVersion" "${APP_VERSION}"
VIAddVersionKey /LANG=1058 "FileVersion" "${APP_FILE_VERSION}"
VIAddVersionKey /LANG=1058 "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey /LANG=1058 "FileDescription" "Інсталятор UaSwitch"
VIAddVersionKey /LANG=1058 "LegalCopyright" "© 2026 ${APP_PUBLISHER}. MIT License"

; MUI2 presentation only. The existing per-user icon is reused without adding assets.
!define MUI_ICON "${SRC_DIR}\..\src\app.ico"
!define MUI_UNICON "${SRC_DIR}\..\src\app.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "Ласкаво просимо до UaSwitch"
!define MUI_WELCOMEPAGE_TEXT "UaSwitch ${APP_VERSION} — конвертація тексту між українською та англійською розкладками.$\r$\n$\r$\nПрограма встановлюється лише для вашого облікового запису до %LOCALAPPDATA%\Programs\UaSwitch. Права адміністратора не потрібні. Ваші налаштування й дані буде збережено."
!define MUI_FINISHPAGE_TITLE "UaSwitch успішно встановлено!"
!define MUI_FINISHPAGE_TEXT "UaSwitch готовий до роботи.$\r$\n$\r$\nНалаштування та особисті дані збережено. Натисніть «Готово», щоб завершити майстер."
!define MUI_FINISHPAGE_BUTTON "Готово"
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP_EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "Запустити UaSwitch"
!define MUI_FINISHPAGE_RUN_FUNCTION LaunchInstalledApp
!define MUI_UNCONFIRMPAGE_TEXT_TOP "Майстер видалить UaSwitch із цього комп’ютера. Налаштування та особисті дані у %APPDATA%\UaSwitch буде збережено."
!define MUI_UNCONFIRMPAGE_TEXT_LOCATION "Розташування встановленої програми:"
!define MUI_UNFINISHPAGE_TITLE "UaSwitch видалено"
!define MUI_UNFINISHPAGE_TEXT "Видалення завершено.$\r$\n$\r$\nОсобисті налаштування та дані у %APPDATA%\UaSwitch залишено на комп’ютері."
!define MUI_INSTFILESPAGE_COLORS "/windows"
!define MUI_INSTFILESPAGE_PROGRESSBAR "smooth"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH
!insertmacro MUI_LANGUAGE "Ukrainian"

; MUI2 calls this only from the interactive finish page when its Run checkbox
; is checked. Silent installs never display that page and never call this.
Function LaunchInstalledApp
  SetOutPath "$INSTDIR"
  ClearErrors
  ExecShell "" "$INSTDIR\${APP_EXE}" "" SW_SHOWNORMAL
  IfErrors launch_installed_app_failed
  Return
launch_installed_app_failed:
  MessageBox MB_OK|MB_ICONEXCLAMATION "UaSwitch встановлено, але програму не вдалося запустити. Запустіть її через меню «Пуск»." /SD IDOK
FunctionEnd

; Another registered location is never overwritten, and a registration that cannot
; be read is unknown, not absent. gTxOk 1 = safe to continue; otherwise gFatalMessage.
Function CheckRegisteredLocation
  StrCpy $gTxOk 0
  Call ReadInstallLocation
  StrCmp $gRegState 2 registered_unknown
  StrCmp $gRegState 1 0 registered_ok
  StrCmp $gRegData $INSTDIR registered_ok
  IfFileExists "$gRegData\${APP_EXE}" 0 registered_ok
  StrCpy $gFatalMessage "Знайдено інсталяцію UaSwitch в іншій теці: $gRegData. Спочатку видаліть її штатним деінсталятором (Параметри Windows → Програми)."
  Return
registered_unknown:
  StrCpy $gFatalMessage "Не вдалося перевірити реєстрацію попередньої інсталяції. Інсталяцію зупинено."
  Return
registered_ok:
  StrCpy $gTxOk 1
FunctionEnd

Function .onInit
  SetShellVarContext current
!ifdef TEST_HOOKS
  StrCpy $gTestFail ""
  ${GetParameters} $0
  ${GetOptions} $0 "--test-fail=" $gTestFail
!endif
  StrCpy $INSTDIR "$LOCALAPPDATA\Programs\UaSwitch"
  Call CheckRegisteredLocation
  StrCmp $gTxOk 1 init_location_ok
  SetErrorLevel 1
  IfSilent init_abort
  MessageBox MB_OK|MB_ICONSTOP "$gFatalMessage" /SD IDOK
init_abort:
  Abort
init_location_ok:
  IfSilent 0 +2
  Return
  MessageBox MB_YESNO|MB_ICONQUESTION "Встановити UaSwitch ${APP_VERSION} для поточного користувача? Налаштування й дані буде збережено." /SD IDYES IDYES init_install_confirmed
  SetErrorLevel 1
  Abort
init_install_confirmed:
FunctionEnd

Function un.onInit
  SetShellVarContext current
  ; NSIS sets $INSTDIR to the directory the uninstaller was started from (or the
  ; _?= value). Only the fixed per-user directory may be uninstalled.
  StrCmp $INSTDIR "$LOCALAPPDATA\Programs\UaSwitch" 0 uninit_wrong_dir
  Call un.ReadInstallLocation
  StrCmp $gRegState 1 0 uninit_wrong_dir
  StrCmp $gRegData $INSTDIR uninit_dir_ok uninit_wrong_dir
uninit_wrong_dir:
  SetErrorLevel 1
  IfSilent uninit_abort
  MessageBox MB_OK|MB_ICONSTOP "Цей деінсталятор не відповідає зареєстрованій інсталяції UaSwitch у %LOCALAPPDATA%\Programs\UaSwitch. Нічого не видалено." /SD IDOK
uninit_abort:
  Abort
uninit_dir_ok:
  IfSilent 0 +2
  Return
  MessageBox MB_YESNO|MB_ICONQUESTION "Видалити UaSwitch? Налаштування та дані в %APPDATA%\UaSwitch буде збережено." /SD IDYES IDYES uninit_confirmed
  SetErrorLevel 1
  Abort
uninit_confirmed:
FunctionEnd

Function .onGUIEnd
  Call ReleaseLocks
FunctionEnd
Function un.onGUIEnd
  Call un.ReleaseLocks
FunctionEnd

Function FailInstall
  Call ReleaseLocks
  SetErrorLevel 1
  IfSilent install_fail_done
  MessageBox MB_OK|MB_ICONSTOP "$gFatalMessage" /SD IDOK
install_fail_done:
  Abort
FunctionEnd
Function un.FailUninstall
  Call un.ReleaseLocks
  SetErrorLevel 1
  IfSilent uninstall_fail_done
  MessageBox MB_OK|MB_ICONSTOP "$gFatalMessage" /SD IDOK
uninstall_fail_done:
  Abort
FunctionEnd

Section "UaSwitch" SEC_MAIN
  Call AcquireLocks
  StrCmp $gLocksOk 1 +3
  StrCpy $gFatalMessage "Не вдалося отримати mutex інсталятора або перевірити mutex UaSwitch. Інсталяцію зупинено."
  Call FailInstall

  ; Re-checked under the lock: the registration may have changed since .onInit.
  Call CheckRegisteredLocation
  StrCmp $gTxOk 1 +2
  Call FailInstall

  ; A failed exclusive open is never treated as proof the image is unused.
  Call CheckInstalledImage
  StrCmp $gImageState 0 process_clear
  StrCpy $gFatalMessage "${MSG_IMAGE_BUSY} Нічого не змінено."
  Call FailInstall
process_clear:

  Call TxRecover
  StrCmp $gTxOk 1 +2
  Call FailInstall
  Call TxInstall
  StrCmp $gTxOk 1 install_done
  Call FailInstall
install_done:
SectionEnd

Section "Uninstall"
  Call un.AcquireLocks
  StrCmp $gLocksOk 1 +3
  StrCpy $gFatalMessage "Не вдалося отримати mutex інсталятора або перевірити mutex UaSwitch."
  Call un.FailUninstall

  Call un.CheckInstalledImage
  StrCmp $gImageState 0 uninstall_process_clear
  StrCpy $gFatalMessage "${MSG_IMAGE_BUSY} Жоден файл не видалено."
  Call un.FailUninstall
uninstall_process_clear:

  Call un.RemoveInstallation
  StrCmp $gTxOk 1 uninstall_done
  Call un.FailUninstall
uninstall_done:
SectionEnd
