//go:build unix

package main

type progressUI struct{}

func startProgressUI(string) *progressUI        { return &progressUI{} }
func (*progressUI) Update(float64, string, string) {}
func (*progressUI) Close()                         {}
