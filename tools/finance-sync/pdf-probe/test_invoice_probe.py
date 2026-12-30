import invoice_probe
import make_synthetic_invoice as synthetic


def test_synthetic_invoice_is_read_and_adds_up(tmp_path, capsys):
    target = tmp_path / "fatura.pdf"
    synthetic.build(target, None)

    assert invoice_probe.main([str(target)]) == 0
    out = capsys.readouterr().out
    assert "Lançamentos reconhecidos: 10" in out
    assert "parcela: 2" in out and "pagamento: 1" in out and "estorno_credito: 1" in out
    assert "encargo_iof: 1" in out and "internacional: 1" in out and "compra: 4" in out
    assert "Total: fatura anterior + lançamentos = total a pagar: confere" in out
    assert "Total: compras = total de compras: confere" in out
    assert "Vencimento: encontrado; data de fechamento via: fechamento" in out
    # Nothing from the document itself reaches the output.
    for secret in ("Mercado", "Farmacia", "Loja", "R$", "189,90", "DEZ", "JAN", "1234", "titular"):
        assert secret not in out


def test_password_is_asked_hidden_and_never_printed(tmp_path, capsys, monkeypatch):
    target = tmp_path / "fatura.pdf"
    synthetic.build(target, "s3nha-sintetica")
    answers = iter(["errada", "s3nha-sintetica"])
    monkeypatch.setattr(invoice_probe.getpass, "getpass", lambda prompt: next(answers))

    assert invoice_probe.main([str(target)]) == 0
    captured = capsys.readouterr()
    assert "Protegido por senha: sim" in captured.out
    assert "Senha não aceita." in captured.err
    assert "s3nha" not in captured.out + captured.err and "errada" not in captured.out + captured.err


def test_three_wrong_passwords_stop_with_an_error(tmp_path, capsys, monkeypatch):
    target = tmp_path / "fatura.pdf"
    synthetic.build(target, "s3nha-sintetica")
    monkeypatch.setattr(invoice_probe.getpass, "getpass", lambda prompt: "errada")

    assert invoice_probe.main([str(target)]) == 1
    assert "ERRO: senha não aceita em 3 tentativas" in capsys.readouterr().out


def test_a_file_that_is_not_a_pdf_is_an_error(tmp_path, capsys):
    target = tmp_path / "fatura.pdf"
    target.write_bytes(b"Data,Valor\n")

    assert invoice_probe.main([str(target)]) == 1
    assert "ERRO:" in capsys.readouterr().out


def test_layout_shapes_carry_no_letters_or_figures():
    import invoice_probe as probe

    report = probe.Report()
    probe.analyse(["12 FEV Mercado Central 3/6", "R$ 1.234,56", "Total a pagar R$ 1.234,56"], report)
    text = probe.render(report, layout=True)
    assert "1x  9 MMM a a 9/9" in text and "a$ 9.9,9" in text
    for leaked in ("Mercado", "Central", "1.234", "234", "12 FEV"):
        assert leaked not in text


def test_nubank_layout_with_date_on_its_own_line():
    import invoice_probe as probe

    lines = [
        "Fatura anterior R$ 100,00",
        "12 FEV", "•••• 1234 Mercado A R$ 30,00",
        "13 FEV", "•••• 1234 Loja B - Parcela 2/6 R$ 20,00",
        "14 FEV", "•••• 1234 Exemplo *Assinatura Mes", "USD 20.00 = BRL 110.00", "Conversão: USD 1.00 = R$ 5,50", "R$ 110,00",
        "14 FEV IOF de \"Exemplo *Assinatura Mes\" R$ 3,85",
        "15 FEV", "Pagamento em 15 FEV \u2212R$ 100,00",
        "16 FEV", "•••• 1234 Restaurante",
        "Total de compras R$ 160,00",
        "Total a pagar R$ 163,85",
    ]
    report = probe.Report()
    probe.analyse(lines, report)
    assert report.entries == 5
    assert report.kinds["compra"] == 1 and report.kinds["parcela"] == 1 and report.kinds["internacional"] == 1
    assert report.kinds["encargo_iof"] == 1 and report.kinds["pagamento"] == 1
    assert report.dated_without_amount == 1
    assert report.checks["fatura anterior + lançamentos = total a pagar"] == "confere"
    assert report.checks["compras = total de compras"] == "confere"
    text = probe.render(report)
    for leaked in ("Mercado", "Restaurante", "Assinatura", "110", "1234"):
        assert leaked not in text


def test_missing_due_date_shows_masked_date_labels():
    import invoice_probe as probe

    report = probe.Report(text_found=True)
    lines = ["Fatura anterior R$ 10,00", "Vence em 15 FEV 27", "Fulano Silva", "03 JAN", "**** 1234 Mercado R$ 1,00",
             "Total de compras R$ 1,00", "Total a pagar R$ 11,00"]
    probe.analyse(lines, report)
    text = probe.render(report)
    assert "Vencimento: não encontrado" in text
    assert "vence em 99 MMM 99" in text
    for leaked in ("Fulano", "Silva", "Mercado", "15", "FEV", "1234"):
        assert leaked not in text
