package main

import (
	"bufio"
	"context"
	"fmt"
	"log"
	"os"
	"sort"
	"sync"
	"time"

	"scanner/internal/engine"
	"scanner/internal/ipsrc"
	"scanner/internal/prober"
	"scanner/internal/result"
	"scanner/internal/xraytest"
)

const (
	scanCount   = 20000
	concurrency = 100
	timeout     = 5 * time.Second
	tries       = 2
	xrayTimeout = 15 * time.Second
	topForXray  = 30
)

func main() {
	configURL := os.Getenv("CLEANIP_CONFIG_URL")
	if configURL == "" {
		log.Fatal("CLEANIP_CONFIG_URL is not set")
	}

	log.Println("Parsing proxy config...")
	baseCfg, err := xraytest.ParseProxyURL(configURL)
	if err != nil {
		log.Fatalf("Failed to parse config URL: %v", err)
	}

	log.Println("Generating Cloudflare IPs...")
	src, err := ipsrc.New(true, false, nil)
	if err != nil {
		log.Fatalf("Failed to create IP source: %v", err)
	}

	ctx, cancel := context.WithTimeout(context.Background(), 45*time.Minute)
	defer cancel()

	log.Printf("Phase 1: Scanning %d IPs (concurrency=%d, timeout=%v, tries=%d)...\n", scanCount, concurrency, timeout, tries)

	var mu sync.Mutex
	var healthy []*result.Result

	eng := engine.New(engine.Config{
		Concurrency: concurrency,
		ProbeConfig: prober.Config{
			Port:    443,
			Mode:    prober.ModeHTTP,
			Tries:   tries,
			Timeout: timeout,
		},
	})

	ipCh := src.Stream(ctx, scanCount)
	eng.Run(ctx, ipCh, func(r *result.Result) {
		if r.IsHealthy() {
			mu.Lock()
			healthy = append(healthy, r)
			mu.Unlock()
		}
	})

	log.Printf("Phase 1 complete: %d/%d healthy IPs found\n", len(healthy), scanCount)

	if len(healthy) == 0 {
		log.Fatal("No healthy IPs found")
	}

	sort.Slice(healthy, func(i, j int) bool {
		return healthy[i].Avg() < healthy[j].Avg()
	})

	top := healthy
	if len(top) > topForXray {
		top = top[:topForXray]
	}

	log.Printf("Phase 2: Validating top %d IPs with Xray (timeout=%v)...\n", len(top), xrayTimeout)

	var validIPs []string
	for _, r := range top {
		ipStr := r.IP.String()

		select {
		case <-ctx.Done():
			log.Fatal("Context cancelled during Phase 2")
		default:
		}

		testCfg := baseCfg.WithEndpoint(ipStr, r.Port)
		vr := xraytest.ValidateConfig(ctx, testCfg, xrayTimeout)

		if vr.Success {
			line := fmt.Sprintf("%s:%d", ipStr, r.Port)
			validIPs = append(validIPs, line)
			log.Printf("  PASS  %s  latency=%v  throughput=%.0fKB/s\n", line, vr.Latency, vr.Throughput/1024)
		} else {
			log.Printf("  FAIL  %s:%d  %s\n", ipStr, r.Port, vr.Error)
		}
	}

	log.Printf("Phase 2 complete: %d validated IPs\n", len(validIPs))

	outputPath := outputFilePath()
	f, err := os.Create(outputPath)
	if err != nil {
		log.Fatalf("Failed to create output file: %v", err)
	}
	defer f.Close()

	w := bufio.NewWriter(f)
	for _, ip := range validIPs {
		fmt.Fprintln(w, ip)
	}
	w.Flush()

	log.Printf("Written %d IPs to %s\n", len(validIPs), outputPath)
}

func outputFilePath() string {
	if p := os.Getenv("CLEANIP_OUTPUT_PATH"); p != "" {
		return p
	}
	return "clean_ips.txt"
}
