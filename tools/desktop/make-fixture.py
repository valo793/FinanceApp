"""Writes the API answers used to validate the analytics layouts without a server.

The figures are those of docs/design/figma/analytics. They exist only in the folder given here: DEBUG builds read it
through FINANCEAPP_FIXTURE (see FixtureHandler.cs) and Release builds have no code for it.

    python tools/desktop/make-fixture.py <folder> [full|empty|old-api|tax]
"""
import json, os, sys, uuid
from datetime import date, timedelta

out, kind = sys.argv[1], (sys.argv[2] if len(sys.argv) > 2 else "full")
TODAY = date(2026, 12, 31)


def write(path, data):
    target = os.path.join(out, *(path + ".json").split("/"))
    os.makedirs(os.path.dirname(target), exist_ok=True)
    with open(target, "w", encoding="utf-8") as f:
        json.dump(data, f, ensure_ascii=False, indent=1)


def ident(name):
    return str(uuid.uuid5(uuid.NAMESPACE_DNS, name))


def month(i):
    first = date(2026, i + 1, 1)
    last = date(2027, 1, 1) if i == 11 else date(2026, i + 2, 1)
    return first.isoformat(), (last - timedelta(days=1)).isoformat()


IPCA = [0.0025, 0.0035, 0.004, 0.0035, 0.003, 0.0025, 0.0015, 0.0035, 0.0035, 0.004, 0.0043, 0.0042]


def points(returns, gains=None):
    """Monthly returns in percent, composed the same way the API does it."""
    rows, total, real, money = [], 1.0, 1.0, 0
    for i, percent in enumerate(returns):
        value = percent / 100
        real_value = (1 + value) / (1 + IPCA[i]) - 1
        total *= 1 + value
        real *= 1 + real_value
        row = {"from": month(i)[0], "to": month(i)[1], "return": round(value, 6), "realReturn": round(real_value, 6),
               "cumulativeReturn": round(total - 1, 6), "cumulativeRealReturn": round(real - 1, 6)}
        if gains:
            money += gains[i]
            row |= {"netGain": gains[i], "cumulativeNetGain": money}
        rows.append(row)
    return rows


def period(net, gross, realized, value, real):
    return {"netGain": net, "grossGain": gross, "costs": gross - net, "realized": realized, "unrealized": net - realized,
            "return": value, "realReturn": real}


write("auth/refresh", {"accessToken": "fixture", "refreshToken": "fixture", "expiresIn": 3600, "requiresMfa": False,
                       "user": {"id": ident("user"), "fullName": "Prévia", "theme": "dark", "email": "previa@example.com", "mfaEnabled": False}})
write("appdata/session", {"AccessToken": "fixture", "RefreshToken": "fixture", "ExpiresIn": 3600})
write("preferences", {"theme": "dark", "density": "comfortable", "showValuesOnStart": True, "defaultDashboardPeriod": "last_6_months"})

empty = kind == "empty"
ASSETS = [
    # name, ticker, type, institution, value, gains of the year, gain/realized of the month, returns, net/gross/realized, return, rank
    ("Fundo Atlas", None, "fund", "Banco Atlas", 64200, [240, 250, 320, 300, 390, 350, 460, 450, 420, 480, 230, 510], (510, 0),
     [.5, .6, .72, .6, .78, .68, .9, .88, .81, .92, .66, .8], (4400, 4900, 0), .0922, 2),
    ("FII Aurora", "AURA11", "fii", "Corretora Sol", 12300, [120, 40, -30, 190, 130, 210, -90, 160, 140, 70, 1230, 310], (310, 110),
     [1.6, .4, -.3, 1.8, 1.2, 2, -.8, 1.4, 1.2, .6, 1.34, 2.58], (2480, 2660, 1650), .1377, 1),
    ("Ação Brisa", "BRSA3", "stock", "Corretora Sol", 7900, [40, -50, 200, 50, 70, 120, 0, 270, 160, 240, 200, -180], (-180, 0),
     [.2, -2.6, 2.1, -.8, 1.8, 2.6, -1.5, .5, -1.05, 1.4, 1.8, -2.25], (1120, 1180, 1100), .0204, 3),
]
if kind == "tax":  # FI17: a CDB with the income tax a redemption today would pay.
    ASSETS.append(("CDB Atlas", None, "cdb", "Banco Atlas", 10840, [70] * 12, (70, 0), [.8] * 12, (840, 840, 0), .084, 4))
TAX = {"CDB Atlas": {"incomeTax": 147.0, "iof": 0.0, "netValue": 10693.0, "nextRateCut": "2027-01-20", "nextRate": .15}}
WATCH = [("FII Estação", "ESTC11", "fii"), ("Horizonte 2035", "HRZN35", "tesouro"), ("Ação Rio Claro", "RCLR3", "stock")]


def investment(name, ticker, kind_, value, gain, watch):
    return {"id": ident(name), "walletId": ident("wallet"), "name": name, "ticker": ticker, "assetType": kind_, "quantity": 0 if watch else 100,
            "averagePrice": 0 if watch else (value - gain) / 100, "currentPrice": value if watch else value / 100, "currencyCode": "BRL", "riskLevel": "moderate",
            "isActive": True, "isWatchlist": watch, "isPinned": False, "totalInvested": 0 if watch else value - gain,
            "currentValue": 0 if watch else value, "gainLossPercent": 0 if watch else round(gain / (value - gain) * 100, 2), "lockVersion": 1,
            "accumulatedYield": 0, "totalReturn": gain}


owned = [] if empty else [investment(a[0], a[1], a[2], a[4], a[8][0], False) for a in ASSETS]
watched = [] if empty else [investment(n, t, k, v, 0, True) for (n, t, k), v in zip(WATCH, (108.4, 3250.9, 14.2))]
write("investments", owned)
write("investments-watchlist", watched)
write("investments/summary", {"totalInvested": sum(x["totalInvested"] for x in owned), "currentValue": sum(x["currentValue"] for x in owned),
                              "gainLossPercent": 0 if empty else 10.46, "activeCount": len(owned), "totalYield": 0, "totalReturn": 0})


def trade(name, kind_, day, quantity, price):
    return {"id": ident(f"{name}{day}{kind_}"), "transactionType": f"investment_{kind_}", "status": "confirmed", "description": f"{kind_} {name}", "competenceDate": day,
            "amountActual": quantity * price, "currencyCode": "BRL", "lockVersion": 1, "investmentId": ident(name), "investmentQuantity": quantity, "unitPrice": price}


# Month-end quotes of the assets with a ticker, and trades to mark on them: one month has a purchase and a sale.
for name, closes in (("FII Aurora", [98, 97, 95, 99, 102, 104, 101, 106, 109, 111, 119, 123]), ("Ação Brisa", [71, 66, 69, 68, 72, 77, 74, 75, 73, 76, 81, 79])):
    write(f"investments/{ident(name)}/candlesticks", [{"date": month(i)[1], "open": c, "high": c, "low": c, "close": c, "volume": 1} for i, c in enumerate(closes)])
trades = [] if empty else [
    trade("FII Aurora", "buy", "2026-03-10", 60, 96), trade("FII Aurora", "buy", "2026-08-12", 60, 103.5), trade("FII Aurora", "sell", "2026-08-25", 20, 106),
    trade("Ação Brisa", "buy", "2026-02-04", 100, 67.8)]
# 246 incomes and expenses through the year, so that with the trades the list has 250 entries in three pages (FI16).
EXPENSE_CATEGORIES = [] if empty else [{"id": ident(f"cat{n}"), "name": n, "icon": i, "color": c, "isActive": True, "lockVersion": 1}
                                       for n, i, c in (("Moradia", "home", "#82A7F0"), ("Mercado", "food", "#E8D48C"), ("Transporte", "card", "#78D9B1"))]
INCOME_CATEGORIES = [] if empty else [{"id": ident("catSalário"), "name": "Salário", "icon": "trend", "color": "#78D9B1", "isActive": True, "lockVersion": 1}]
entries = [] if empty else [
    {"id": ident(f"entry{i}"), "transactionType": "income" if i % 6 == 0 else "expense", "status": "planned" if i < 4 else "confirmed",
     "description": "Salário" if i % 6 == 0 else ("Aluguel", "Mercado do bairro", "Ônibus", "Feira", "Conta de luz")[i % 5], "competenceDate": (TODAY - timedelta(days=i * 362 // 246)).isoformat(),
     "amountExpected": 8650 if i % 6 == 0 else 40 + (i * 37) % 600, "amountActual": None if i < 4 else (8650 if i % 6 == 0 else 40 + (i * 37) % 600),
     "currencyCode": "BRL", "lockVersion": 1, "accountId": ident("account" if i % 6 == 0 else ("account-card", "account", "account-card", "account-save", "account-old")[i % 5]),
     "incomeCategoryId": INCOME_CATEGORIES[0]["id"] if i % 6 == 0 else None, "expenseCategoryId": None if i % 6 == 0 else EXPENSE_CATEGORIES[i % 3]["id"]}
    for i in range(246)]
listed = sorted(entries + trades, key=lambda x: x["competenceDate"], reverse=True)
for page in range(max(1, (len(listed) + 99) // 100)):
    write("transactions" if page == 0 else f"transactions-{page + 1}",
          {"items": listed[page * 100:(page + 1) * 100], "page": page + 1, "pageSize": 100, "totalCount": len(listed)})
write("accounts", [{"id": ident("account"), "name": "Banco Atlas", "accountType": "checking", "currencyCode": "BRL", "openingBalance": 0,
                    "currentBalanceCached": 0 if empty else 20240, "includeInNetWorth": True, "isManual": True, "isActive": True, "lockVersion": 1}]
      + ([] if empty else [
          {"id": ident(key), "name": name, "accountType": kind, "currencyCode": currency, "openingBalance": 0, "currentBalanceCached": balance,
           "includeInNetWorth": True, "isManual": True, "isActive": active, "lockVersion": 1}
          for key, name, kind, currency, balance, active in (
              ("account-usd", "Conta Global", "checking", "USD", 1250, True), ("account-card", "Cartão Aurora", "credit_card", "BRL", -1840.35, True),
              ("account-save", "Reserva Brisa", "savings", "BRL", 12600, True), ("account-old", "Carteira antiga", "cash", "BRL", 35, False))]))
write("categories/expense", EXPENSE_CATEGORIES)
write("categories/income", INCOME_CATEGORIES)
write("wallets", [])
RULES = [] if empty else [
    {"id": ident("rule-rent"), "transactionKind": "expense", "accountId": ident("account"), "expenseCategoryId": EXPENSE_CATEGORIES[0]["id"], "description": "Aluguel",
     "frequency": "monthly", "intervalValue": 1, "startDate": "2026-01-31", "nextRunDate": "2026-12-31", "defaultAmount": 2100, "currencyCode": "BRL",
     "autoConfirm": True, "isPaused": False, "isActive": True, "lockVersion": 1},
    {"id": ident("rule-salary"), "transactionKind": "income", "accountId": ident("account"), "incomeCategoryId": INCOME_CATEGORIES[0]["id"], "description": "Salário",
     "frequency": "monthly", "intervalValue": 1, "startDate": "2026-01-20", "nextRunDate": "2026-12-20", "defaultAmount": 8650, "currencyCode": "BRL",
     "autoConfirm": True, "isPaused": False, "isActive": True, "lockVersion": 1}]
write("recurring", RULES)
write("dashboards/overview", {
    "currentBalance": 0 if empty else 20240, "projectedBalance": 0 if empty else 18990.5, "monthIncome": 0 if empty else 8650,
    "monthExpenses": 0 if empty else 5150, "netResult": 0 if empty else 3500, "investedNetWorth": 0 if empty else 84400,
    "pendingRecurrences": 0 if empty else 3, "criticalAlerts": 0,
    "expenseByCategory": [] if empty else [{"name": n, "amount": v, "percentage": p} for n, v, p in
                                           (("Moradia", 2100, 40.8), ("Mercado", 1240, 24.1), ("Transporte", 690, 13.4), ("Saúde", 480, 9.3), ("Lazer", 390, 7.6), ("Outros", 250, 4.8))],
    "cashflowSeries": [], "netWorthSeries": [], "waterfallSeries": []})

if kind == "old-api":
    sys.exit()

# Answers that only APIs from FI16 on give.
with open(os.path.join(out, "dashboards", "overview.json"), encoding="utf-8") as f:
    overview = json.load(f)
write("dashboards/overview", overview | {"availableBalance": 0 if empty else 20240, "projectedAvailableBalance": 0 if empty else 18990.5})
write("recurring/occurrences", [
    {"recurringId": r["id"], "date": d, "description": r["description"], "transactionKind": r["transactionKind"], "accountId": r["accountId"],
     "amount": r["defaultAmount"], "currencyCode": "BRL"}
    for r in RULES for d in (("2026-12-31", "2027-01-31") if r["description"] == "Aluguel" else ("2026-12-20", "2027-01-20"))])

GAINS = [400, 240, 490, 540, 590, 680, 370, 880, 720, 790, 1660, 640]
RETURNS = [.55, .28, .64, .72, .78, .91, .46, 1.12, .87, .96, 1.87, .62]
CONTRIBUTIONS = [600, 2000, 1950, 2000, 2000, 2000, 2000, 2050, 1950, 2000, 1950, 3500]
INCOME = [5950, 6600, 6480, 6900, 6600, 7150, 7000, 7400, 7150, 7650, 7900, 8650]
EXPENSES = [5450, 4600, 4530, 4900, 4600, 5150, 5000, 5350, 5200, 5650, 5950, 5150]

months, capital, gained = [], 72640, 0
for i in range(12):
    capital += CONTRIBUTIONS[i]
    gained += GAINS[i]
    months.append({"from": month(i)[0], "to": month(i)[1], "netWorth": capital + gained, "netCapital": capital, "income": INCOME[i],
                   "expenses": EXPENSES[i], "cashFlow": INCOME[i] - EXPENSES[i], "netContributions": CONTRIBUTIONS[i], "netGain": GAINS[i]})

nothing = period(0, 0, 0, None, None)
year = nothing if empty else period(8000, 8740, 2750, .1020, .0596)
warnings = [] if empty else [{"code": "inflation_estimated", "message": "IPCA de 12/2026 ainda não publicado; repetimos o último valor."}]
if empty:
    months = [{"from": "2026-12-01", "to": "2026-12-31"} | dict.fromkeys(("netWorth", "netCapital", "income", "expenses", "cashFlow", "netContributions", "netGain"), 0)]
write("analytics/overview", {
    "from": months[0]["from"], "to": TODAY.isoformat(), "netWorth": months[-1]["netWorth"], "cash": 0 if empty else 20240, "invested": 0 if empty else 84400,
    "netContributions": sum(CONTRIBUTIONS) if not empty else 0, "performance": year, "inflation": None if empty else .04, "months": months,
    "movers": [] if empty else [{"investmentId": ident(a[0]), "name": a[0], "netGain": a[6][0], "return": a[7][-1] / 100} for a in ASSETS], "warnings": warnings})
# The "Período padrão" of the preferences (6 months) asks for this one (FI16).
with open(os.path.join(out, "analytics", "overview.json"), encoding="utf-8") as f:
    overview = json.load(f)
write("analytics/overview-6", overview | {"from": overview["months"][-6:][0]["from"], "months": overview["months"][-6:]})

assets = [] if empty else [{
    "investmentId": ident(a[0]), "name": a[0], "ticker": a[1], "assetType": a[2], "institution": a[3], "priceSource": "market", "value": a[4],
    "period": period(*a[8], a[9], round((1 + a[9]) / 1.04 - 1, 4)), "returnRank": a[10], "months": points(a[7], a[5]), **({"tax": TAX[a[0]]} if a[0] in TAX else {})} for a in ASSETS]
filters = {"assetTypes": sorted({a["assetType"] for a in assets}), "institutions": sorted({a["institution"] for a in assets}),
           "assets": [{k: a[k] for k in ("investmentId", "name", "assetType", "institution")} for a in assets]}
performance = {
    "from": "2026-01-01", "to": TODAY.isoformat(), "currentMonth": nothing if empty else period(640, 700, 110, .0062, .0020), "period": year,
    "yearlyMoneyWeightedReturn": None if empty else .1015, "months": [] if empty else points(RETURNS, GAINS), "assets": assets,
    "byAssetType": [] if empty else [{"key": "fund", "netGain": 4400, "share": .55}, {"key": "fii", "netGain": 2480, "share": .31}, {"key": "stock", "netGain": 1120, "share": .14}],
    "byInstitution": [] if empty else [{"key": "Banco Atlas", "netGain": 4400, "share": .55}, {"key": "Corretora Sol", "netGain": 3600, "share": .45}],
    "filters": filters, "warnings": warnings}
write("analytics/performance", performance)
for asset, source in zip(assets, ASSETS):
    gain, realized = source[6]
    write(f"analytics/performance-{asset['investmentId']}", performance | {
        "currentMonth": period(gain, gain, realized, source[7][-1] / 100, None), "period": asset["period"], "months": asset["months"], "assets": [asset]})


def steady(total):
    return [((1 + total) ** (1 / 12) - 1) * 100] * 12


def wavy(total, wave):
    flat = steady(total)[0]
    return [flat + x for x in wave]


SWING = [.3, -.9, 1.4, -1.1, 1.7, -1.2, 1.0, .2, -.5, 1.1, -1.3, .1]
REFERENCES = [("cdi", .0960, [.78, .74, .75, .70, .78, .74, .71, .82, .76, .81, .79, .87]), ("cdb_110_cdi", .1061, None), ("ipca", .04, [x * 100 for x in IPCA]),
              ("selic", .0985, None), ("ibovespa", .1240, wavy(.124, SWING)), ("sp500_brl", .1480, wavy(.148, SWING[::-1])), ("personal_target", .11, None)]
write("analytics/comparison", {
    "from": "2026-01-01", "to": TODAY.isoformat(), "return": year["return"], "realReturn": year["realReturn"], "inflation": None if empty else .04,
    "months": [] if empty else points(RETURNS, GAINS),
    "references": [{"code": c, "return": None if empty else t, "excess": None if empty else round(.102 - t, 4), "months": [] if empty else points(m or steady(t))}
                   for c, t, m in REFERENCES],
    "assets": sorted([{"investmentId": ident(a[0]), "name": a[0], "return": a[9], "cdiReturn": .096, "excessOverCdi": round(a[9] - .096, 4)} for a in ASSETS],
                     key=lambda x: -x["excessOverCdi"]) if not empty else [],
    "filters": filters, "warnings": warnings})


def prices(close, short, long):
    return [{"date": month(i)[1], "close": c, "average50": s, "average200": l} for i, (c, s, l) in enumerate(zip(close, short, long))]


def watch_asset(i, rank, sessions, indicators, alerts, series):
    name, ticker, kind_ = WATCH[i]
    return {"investmentId": ident(name), "name": name, "ticker": ticker, "assetType": kind_, "currencyCode": "BRL", "rank": rank, "sessions": sessions,
            "lastSession": "2026-12-30", "indicators": indicators, "alerts": alerts, "months": series}


def indicators(close, short, long, high, drawdown, volatility, trend):
    return {"lastClose": close, "average50": short, "average200": long, "distanceFromHigh": high, "maxDrawdown": drawdown, "yearlyVolatility": volatility, "trend": trend}


station = prices([101.4, 96.3, 89, 82, 87.5, 90.4, 93.2, 95.5, 98.1, 96.6, 102, 108.4], [100, 99, 97, 92, 88, 87, 89, 92, 94, 95, 98, 101.2],
                 [92, 92.5, 93, 93.2, 93, 93, 93.1, 93.3, 94, 94.8, 95.5, 96.3])
horizon = prices([3480, 3440, 3390, 3300, 3210, 3120, 3050, 3110, 3190, 3260, 3230, 3250.9], [3450, 3440, 3420, 3370, 3300, 3220, 3140, 3110, 3130, 3180, 3220, 3235],
                 [3300, 3310, 3320, 3325, 3320, 3305, 3290, 3275, 3265, 3260, 3255, 3250])
write("analytics/watchlist", {
    "from": "2026-01-01", "to": TODAY.isoformat(), "minimumSessions": 200, "warnings": [],
    "assets": [] if empty else [
        watch_asset(0, 1, 252, indicators(108.4, 101.2, 96.3, 0, -.19, .186, "up"), [{"code": "above_range", "value": 108.4, "reference": 104}], station),
        watch_asset(1, 2, 252, indicators(3250.9, 3235, 3250, -.064, -.122, .118, "sideways"), [{"code": "averages_crossed_down", "value": 3235, "reference": 3250}], horizon),
        watch_asset(2, None, 18, None, [], [{"date": "2026-12-30", "close": 14.2, "average50": None, "average200": None}])]})


def scenario(code, real, horizon_months, start, contribution, target):
    rate = (1 + real) ** (1 / 12) - 1
    balance = lambda n: start * (1 + rate) ** n + contribution * (((1 + rate) ** n - 1) / rate)
    final, inflation = balance(horizon_months), 1.04 ** (horizon_months / 12)
    growth = (1 + rate) ** horizon_months
    return {"code": code, "realReturn": real, "nominalReturn": round((1 + real) * 1.04 - 1, 4), "realBalance": round(final, 2), "nominalBalance": round(final * inflation, 2),
            "realMonthlyIncome": round(final * .04 / 12, 2), "nominalMonthlyIncome": round(final * inflation * .04 / 12, 2),
            "minimumMonthlyContribution": round((target - start * growth) * rate / (growth - 1), 2) if target else None,
            "realBalances": [round(balance(n), 2) for n in range(0, horizon_months + 1, 12)]}


years, start, contribution, target = (10, 0, 0, None) if empty else (12, 104640, 3500, 800000)
settings = {"targetAmount": target, "targetDate": None if empty else "2038-12-31", "monthlyContribution": None if empty else 3500,
            "desiredMonthlyIncome": None if empty else 4000, "personalReturnTarget": None if empty else .11, "withdrawalRate": .04, "inflationRate": .04,
            "pessimisticRealReturn": .02, "baseRealReturn": .04, "optimisticRealReturn": .06}
write("analytics/projections", {
    "startingAmount": start, "horizon": f"{2026 + years}-12-31", "months": years * 12, "monthlyContribution": contribution, "contributionIsEstimated": empty,
    "capitalForDesiredIncome": None if empty else 1200000, "settings": settings, "checkpoints": [f"{2026 + y}-12-31" for y in range(years + 1)],
    "scenarios": [scenario(c, r, years * 12, start, contribution, target) for c, r in (("pessimistic", .02), ("base", .04), ("optimistic", .06))], "warnings": []})
