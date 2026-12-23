package main

import (
	"encoding/json"
	"errors"
	"regexp"
	"slices"
	"strconv"
	"strings"

	"github.com/volcengine/volcengine-go-sdk/volcengine"
	"github.com/volcengine/volcengine-go-sdk/volcengine/universal"
)

func rechargeAction(action string) bool {
	switch action {
	case "OnlineRecharge", "QueryPayWithMethod", "Pay", "QueryPay":
		return true
	}
	return false
}

func rechargeRequest(cfg *volcengine.Config, action string, body map[string]interface{}) (universal.RequestUniversal, error) {
	invalid := errors.New("invalid recharge request")
	fields := ""
	switch action {
	case "OnlineRecharge":
		fields = "FundSubjectNo SettlementCurrency SettlementAmount PayDDL"
		stamp, ok := body["PayDDL"].(json.Number)
		n, err := stamp.Int64()
		if body["FundSubjectNo"] != "3423" || body["SettlementCurrency"] != "CNY" || !rechargeAmount(body["SettlementAmount"]) || !ok || err != nil || n <= 0 {
			return universal.RequestUniversal{}, invalid
		}
	case "QueryPayWithMethod", "QueryPay":
		fields = "PayNo"
		if !rechargeID(body["PayNo"]) {
			return universal.RequestUniversal{}, invalid
		}
	case "Pay":
		fields = "CashierType PayNo PayerID BizNo ReturnUrl PayMethodAmountList OsType BizAmount RepayAmountNonce RepayAmount QrImgSize"
		methods, ok := body["PayMethodAmountList"].([]interface{})
		if !ok || len(methods) != 1 {
			return universal.RequestUniversal{}, invalid
		}
		method, ok := methods[0].(map[string]interface{})
		if !ok || len(method) != 2 || method["PayMethod"] != json.Number("3") || !rechargeAmount(method["Amount"]) || method["Amount"] != body["BizAmount"] {
			return universal.RequestUniversal{}, invalid
		}
		if body["CashierType"] != "qrcode" || body["OsType"] != "pc" || body["ReturnUrl"] != "https://console.volcengine.com/finance/fund/recharge" ||
			body["RepayAmount"] != "0" || body["QrImgSize"] != json.Number("512") || !rechargeID(body["PayNo"]) || !rechargePayerID(body["PayerID"]) || !rechargeID(body["BizNo"]) {
			return universal.RequestUniversal{}, invalid
		}
		if nonce, ok := body["RepayAmountNonce"].(string); !ok || len(nonce) > 512 {
			return universal.RequestUniversal{}, invalid
		}
	default:
		return universal.RequestUniversal{}, invalid
	}
	for key := range body {
		if !slices.Contains(strings.Fields(fields), key) {
			return universal.RequestUniversal{}, invalid
		}
	}
	cfg.WithRegion("cn-north-1")
	return universal.RequestUniversal{ServiceName: "bill_volcano_engine", Action: action, Version: "2020-01-01", HttpMethod: universal.POST, ContentType: universal.ApplicationJSON}, nil
}

func rechargePayerID(value interface{}) bool {
	number, ok := value.(json.Number)
	if !ok || !regexp.MustCompile(`^[1-9][0-9]{0,19}$`).MatchString(string(number)) {
		return false
	}
	_, err := strconv.ParseUint(string(number), 10, 64)
	return err == nil
}

func rechargeID(value interface{}) bool {
	s, ok := value.(string)
	return ok && regexp.MustCompile(`^[A-Za-z0-9_-]{1,128}$`).MatchString(s)
}

func rechargeAmount(value interface{}) bool {
	s, ok := value.(string)
	return ok && regexp.MustCompile(`^(0|[1-9][0-9]{0,6})(\.[0-9]{1,2})?$`).MatchString(s) && strings.Trim(s, "0.") != ""
}
