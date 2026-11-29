//go:build windows

package main

import (
	"fmt"
	"runtime"
	"sync"
	"syscall"
	"unsafe"
)

// Native Win32 progress splash dialog shown automatically when the single-exe JavaFarmer
// launcher extracts or verifies the bundled game + VS Code (+14 ext) + RStudio + R + tidyverse + Beekeeper Studio.
type progressUI struct {
	mu      sync.Mutex
	closed  bool
	hwnd    uintptr
	barHwnd uintptr
	lblHwnd uintptr
	subHwnd uintptr
	done    chan struct{}
}

var (
	comctl32                 = syscall.NewLazyDLL("comctl32.dll")
	gdi32                    = syscall.NewLazyDLL("gdi32.dll")
	kernel32                 = syscall.NewLazyDLL("kernel32.dll")
	procInitCommonControlsEx = comctl32.NewProc("InitCommonControlsEx")
	procRegisterClassExW     = user32.NewProc("RegisterClassExW")
	procCreateWindowExW      = user32.NewProc("CreateWindowExW")
	procDefWindowProcW       = user32.NewProc("DefWindowProcW")
	procShowWindow           = user32.NewProc("ShowWindow")
	procUpdateWindow         = user32.NewProc("UpdateWindow")
	procDestroyWindow        = user32.NewProc("DestroyWindow")
	procPostMessageW         = user32.NewProc("PostMessageW")
	procSendMessageW         = user32.NewProc("SendMessageW")
	procGetMessageW          = user32.NewProc("GetMessageW")
	procTranslateMessage     = user32.NewProc("TranslateMessage")
	procDispatchMessageW     = user32.NewProc("DispatchMessageW")
	procPostQuitMessage      = user32.NewProc("PostQuitMessage")
	procSetWindowTextW       = user32.NewProc("SetWindowTextW")
	procGetSystemMetrics     = user32.NewProc("GetSystemMetrics")
	procCreateFontW          = gdi32.NewProc("CreateFontW")
	procCreateSolidBrush     = gdi32.NewProc("CreateSolidBrush")
	procSetBkMode            = gdi32.NewProc("SetBkMode")
	procSetTextColor         = gdi32.NewProc("SetTextColor")
	procGetModuleHandleW     = kernel32.NewProc("GetModuleHandleW")
)

const (
	wsPopup           = 0x80000000
	wsCaption         = 0x00C00000
	wsBorder          = 0x00800000
	wsChild           = 0x40000000
	wsVisible         = 0x10000000
	wsExTopmost       = 0x00000008
	wsExAppWindow     = 0x00040000
	pbsSmooth         = 0x01
	swShow            = 5
	wmClose           = 0x0010
	wmDestroy         = 0x0002
	wmSetFont         = 0x0030
	wmCtlColorStatic  = 0x0138
	pbmSetRange32     = 0x0406
	pbmSetPos         = 0x0402
	iccProgressClass  = 0x00000020
	smCxScreen        = 0
	smCyScreen        = 1
	transparentBkMode = 1
)

type initCommonControlsEx struct {
	dwSize uint32
	dwICC  uint32
}

type wndClassExW struct {
	cbSize        uint32
	style         uint32
	lpfnWndProc   uintptr
	cbClsExtra    int32
	cbWndExtra    int32
	hInstance     uintptr
	hIcon         uintptr
	hCursor       uintptr
	hbrBackground uintptr
	lpszMenuName  *uint16
	lpszClassName *uint16
	hIconSm       uintptr
}

type winMsg struct {
	hwnd    uintptr
	message uint32
	wParam  uintptr
	lParam  uintptr
	time    uint32
	ptX     int32
	ptY     int32
}

var (
	splashBgBrush uintptr
	splashClass   = "JavaFarmerSplashProgressClass"
)

func splashWndProc(hwnd, msg, wParam, lParam uintptr) uintptr {
	switch msg {
	case wmCtlColorStatic:
		procSetBkMode.Call(wParam, transparentBkMode)
		procSetTextColor.Call(wParam, 0x00F0E8E2) // light slate text (BGR)
		return splashBgBrush
	case wmClose:
		procDestroyWindow.Call(hwnd)
		return 0
	case wmDestroy:
		procPostQuitMessage.Call(0)
		return 0
	}
	r, _, _ := procDefWindowProcW.Call(hwnd, msg, wParam, lParam)
	return r
}

func startProgressUI(initialTitle string) *progressUI {
	ui := &progressUI{done: make(chan struct{})}
	ready := make(chan struct{})

	go func() {
		runtime.LockOSThread()
		defer runtime.UnlockOSThread()
		defer close(ui.done)

		icc := initCommonControlsEx{dwSize: uint32(unsafe.Sizeof(initCommonControlsEx{})), dwICC: iccProgressClass}
		procInitCommonControlsEx.Call(uintptr(unsafe.Pointer(&icc)))

		hInst, _, _ := procGetModuleHandleW.Call(0)
		splashBgBrush, _, _ = procCreateSolidBrush.Call(0x00201A14) // dark slate RGB(20, 26, 32) in BGR

		clsPtr, _ := syscall.UTF16PtrFromString(splashClass)
		wc := wndClassExW{
			cbSize:        uint32(unsafe.Sizeof(wndClassExW{})),
			lpfnWndProc:   syscall.NewCallback(splashWndProc),
			hInstance:     hInst,
			hbrBackground: splashBgBrush,
			lpszClassName: clsPtr,
		}
		procRegisterClassExW.Call(uintptr(unsafe.Pointer(&wc)))

		const winW, winH = 520, 172
		scrW, _, _ := procGetSystemMetrics.Call(smCxScreen)
		scrH, _, _ := procGetSystemMetrics.Call(smCyScreen)
		x := (int(scrW) - winW) / 2
		y := (int(scrH) - winH) / 2

		titlePtr, _ := syscall.UTF16PtrFromString("JavaFarmer Studio — Preparing Offline Package")
		hwnd, _, _ := procCreateWindowExW.Call(
			wsExTopmost|wsExAppWindow,
			uintptr(unsafe.Pointer(clsPtr)),
			uintptr(unsafe.Pointer(titlePtr)),
			wsPopup|wsCaption|wsBorder|wsVisible,
			uintptr(x), uintptr(y), winW, winH,
			0, 0, hInst, 0,
		)
		if hwnd == 0 {
			close(ready)
			return
		}

		fontName, _ := syscall.UTF16PtrFromString("Segoe UI")
		titleFont, _, _ := procCreateFontW.Call(uintptr(^uint32(17)+1), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, uintptr(unsafe.Pointer(fontName)))
		bodyFont, _, _ := procCreateFontW.Call(uintptr(^uint32(13)+1), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, uintptr(unsafe.Pointer(fontName)))

		staticCls, _ := syscall.UTF16PtrFromString("STATIC")
		progCls, _ := syscall.UTF16PtrFromString("msctls_progress32")
		initPtr, _ := syscall.UTF16PtrFromString(initialTitle)
		subPtr, _ := syscall.UTF16PtrFromString("Includes Game, BepInEx, VS Code (+14 ext), RStudio + tidyverse & Beekeeper Studio")

		lblHwnd, _, _ := procCreateWindowExW.Call(0, uintptr(unsafe.Pointer(staticCls)), uintptr(unsafe.Pointer(initPtr)),
			wsChild|wsVisible, 22, 18, 470, 26, hwnd, 0, hInst, 0)
		barHwnd, _, _ := procCreateWindowExW.Call(0, uintptr(unsafe.Pointer(progCls)), 0,
			wsChild|wsVisible|pbsSmooth, 22, 54, 470, 24, hwnd, 0, hInst, 0)
		subHwnd, _, _ := procCreateWindowExW.Call(0, uintptr(unsafe.Pointer(staticCls)), uintptr(unsafe.Pointer(subPtr)),
			wsChild|wsVisible, 22, 90, 470, 36, hwnd, 0, hInst, 0)

		procSendMessageW.Call(lblHwnd, wmSetFont, titleFont, 1)
		procSendMessageW.Call(subHwnd, wmSetFont, bodyFont, 1)
		procSendMessageW.Call(barHwnd, pbmSetRange32, 0, 1000)
		procSendMessageW.Call(barHwnd, pbmSetPos, 0, 0)

		procShowWindow.Call(hwnd, swShow)
		procUpdateWindow.Call(hwnd)

		ui.mu.Lock()
		ui.hwnd = hwnd
		ui.barHwnd = barHwnd
		ui.lblHwnd = lblHwnd
		ui.subHwnd = subHwnd
		ui.mu.Unlock()
		close(ready)

		var m winMsg
		for {
			ret, _, _ := procGetMessageW.Call(uintptr(unsafe.Pointer(&m)), 0, 0, 0)
			if int32(ret) <= 0 {
				break
			}
			procTranslateMessage.Call(uintptr(unsafe.Pointer(&m)))
			procDispatchMessageW.Call(uintptr(unsafe.Pointer(&m)))
		}
	}()

	<-ready
	return ui
}

func (p *progressUI) Update(pct float64, headline, detail string) {
	if p == nil {
		return
	}
	p.mu.Lock()
	defer p.mu.Unlock()
	if p.closed || p.hwnd == 0 {
		return
	}
	if pct < 0 {
		pct = 0
	}
	if pct > 100 {
		pct = 100
	}
	pos := uintptr(int(pct * 10))
	procSendMessageW.Call(p.barHwnd, pbmSetPos, pos, 0)
	if headline != "" {
		if ptr, err := syscall.UTF16PtrFromString(fmt.Sprintf("%s  (%.0f%%)", headline, pct)); err == nil {
			procSetWindowTextW.Call(p.lblHwnd, uintptr(unsafe.Pointer(ptr)))
		}
	}
	if detail != "" {
		if ptr, err := syscall.UTF16PtrFromString(detail); err == nil {
			procSetWindowTextW.Call(p.subHwnd, uintptr(unsafe.Pointer(ptr)))
		}
	}
}

func (p *progressUI) Close() {
	if p == nil {
		return
	}
	p.mu.Lock()
	if p.closed {
		p.mu.Unlock()
		return
	}
	p.closed = true
	hwnd := p.hwnd
	p.mu.Unlock()
	if hwnd != 0 {
		procPostMessageW.Call(hwnd, wmClose, 0, 0)
	}
	<-p.done
}
