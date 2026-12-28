using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SistemaAlertaCapital.Models;
using SistemaAlertaCapital.Services;

namespace SistemaAlertaCapital.Tests;

public class SugestaoPromocaoServiceTests
{
    private static Produto CriarProdutoPadrao(
        decimal custo = 80m,
        decimal precoVenda = 100m,
        int diasSemVenda = 250,
        int estoque = 10) => new()
    {
        IdProduto = 1,
        NomeProduto = "Furadeira Exemplo",
        CustoUnitario = custo,
        PrecoVenda = precoVenda,
        DiasSemVenda = diasSemVenda,
        QuantidadeEstoque = estoque,
        ValorImobilizado = custo * estoque
    };

    private static (SugestaoPromocaoService Service, RegrasPromocao Regras, FakeHttpMessageHandler Handler)
        CriarServico(string? chaveApi)
    {
        var configuracao = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Promocao:DescontoAte270Dias"] = "10",
                ["Promocao:DescontoAte365Dias"] = "20",
                ["Promocao:DescontoAcima365Dias"] = "30",
                ["IA:Endpoint"] = "https://gemini.test/v1beta/models",
                ["IA:Modelo"] = "modelo-teste",
                ["IA:TempoLimiteSegundos"] = "30",
                ["IA:ChaveApi"] = chaveApi
            })
            .Build();

        var regras = new RegrasPromocao(configuracao);
        var handler = new FakeHttpMessageHandler();
        var httpClient = new HttpClient(handler);
        var service = new SugestaoPromocaoService(
            httpClient,
            regras,
            configuracao,
            NullLogger<SugestaoPromocaoService>.Instance);

        return (service, regras, handler);
    }

    private static string EnveloparRespostaGemini(string textoResposta)
    {
        var envelope = new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[]
                        {
                            new { text = textoResposta }
                        }
                    }
                }
            }
        };

        return JsonSerializer.Serialize(envelope);
    }

    private static string CriarJsonIA(
        decimal precoPromocional,
        string tipoPromocao = "Queima de estoque",
        string justificativa = "Justificativa da IA.",
        string mensagem = "Mensagem original da IA.")
    {
        return JsonSerializer.Serialize(new
        {
            tipoPromocao,
            precoPromocional,
            justificativa,
            mensagem
        });
    }

    [Fact]
    public async Task GerarAsync_SemChaveApi_UsaSugestaoPadraoENaoChamaHttp()
    {
        var (service, regras, handler) = CriarServico(chaveApi: "");
        var produto = CriarProdutoPadrao();
        var esperado = regras.SugestaoPadrao(produto);

        var resultado = await service.GerarAsync(produto);

        Assert.Equal(0, handler.QuantidadeChamadas);
        Assert.False(resultado.GeradaPorIA);
        Assert.Equal(esperado.PrecoPromocional, resultado.PrecoPromocional);
        Assert.Equal(esperado.TipoPromocao, resultado.TipoPromocao);
        Assert.Equal(esperado.Mensagem, resultado.Mensagem);
    }

    [Fact]
    public async Task GerarAsync_PrecoDaIAAbaixoDoCusto_ElevaAoCustoERefazMensagem()
    {
        var (service, regras, handler) = CriarServico(chaveApi: "chave-ficticia");
        var produto = CriarProdutoPadrao(custo: 80m, precoVenda: 100m);
        var jsonIA = CriarJsonIA(precoPromocional: 50m, mensagem: "Promoção imperdível por R$ 50,00!");
        handler.Enfileirar(HttpStatusCode.OK, EnveloparRespostaGemini(jsonIA));

        var resultado = await service.GerarAsync(produto);

        Assert.Equal(1, handler.QuantidadeChamadas);
        Assert.True(resultado.GeradaPorIA);
        Assert.True(resultado.PrecoAjustadoPeloPiso);
        Assert.Equal(produto.CustoUnitario, resultado.PrecoPromocional);
        Assert.Equal(regras.MensagemPadrao(produto, produto.CustoUnitario), resultado.Mensagem);
        Assert.DoesNotContain("R$ 50,00", resultado.Mensagem);
        Assert.Contains("abaixo do custo", resultado.Justificativa);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-15)]
    [InlineData(100)]
    [InlineData(120)]
    public async Task GerarAsync_PrecoDaIAInvalido_UsaSugestaoPadrao(decimal precoInvalido)
    {
        var (service, regras, handler) = CriarServico(chaveApi: "chave-ficticia");
        var produto = CriarProdutoPadrao(custo: 50m, precoVenda: 100m);
        var esperado = regras.SugestaoPadrao(produto);
        handler.Enfileirar(HttpStatusCode.OK, EnveloparRespostaGemini(CriarJsonIA(precoInvalido)));

        var resultado = await service.GerarAsync(produto);

        Assert.Equal(1, handler.QuantidadeChamadas);
        Assert.False(resultado.GeradaPorIA);
        Assert.Equal(esperado.PrecoPromocional, resultado.PrecoPromocional);
        Assert.Equal(esperado.Mensagem, resultado.Mensagem);
    }

    [Theory]
    [InlineData("{ json quebrado")]
    [InlineData("{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"{ invalido\"}]}}]}")]
    public async Task GerarAsync_JsonInvalido_UsaSugestaoPadraoSemLancarExcecao(string corpoInvalido)
    {
        var (service, regras, handler) = CriarServico(chaveApi: "chave-ficticia");
        var produto = CriarProdutoPadrao();
        var esperado = regras.SugestaoPadrao(produto);
        handler.Enfileirar(HttpStatusCode.OK, corpoInvalido);

        var resultado = await service.GerarAsync(produto);

        Assert.Equal(1, handler.QuantidadeChamadas);
        Assert.False(resultado.GeradaPorIA);
        Assert.Equal(esperado.PrecoPromocional, resultado.PrecoPromocional);
        Assert.Equal(esperado.Mensagem, resultado.Mensagem);
    }

    [Fact]
    public async Task GerarAsync_Erro429_UsaSugestaoPadraoSemLancarExcecao()
    {
        var (service, regras, handler) = CriarServico(chaveApi: "chave-ficticia");
        var produto = CriarProdutoPadrao();
        var esperado = regras.SugestaoPadrao(produto);
        handler.Enfileirar(HttpStatusCode.TooManyRequests, "{\"error\":\"quota exceeded\"}");

        var resultado = await service.GerarAsync(produto);

        Assert.Equal(1, handler.QuantidadeChamadas);
        Assert.False(resultado.GeradaPorIA);
        Assert.Equal(esperado.PrecoPromocional, resultado.PrecoPromocional);
        Assert.Equal(esperado.Mensagem, resultado.Mensagem);
    }

    [Fact]
    public async Task GerarAsync_Primeiro503DepoisSucesso_FazDuasChamadasEUsaRespostaDaIA()
    {
        var (service, _, handler) = CriarServico(chaveApi: "chave-ficticia");
        var produto = CriarProdutoPadrao(custo: 70m, precoVenda: 100m);
        var mensagemIA = "Aproveite a Furadeira Exemplo de R$ 100,00 por R$ 85,00!";
        var jsonIA = CriarJsonIA(
            precoPromocional: 85m,
            tipoPromocao: "Desconto direto",
            justificativa: "Bom desconto para girar o estoque.",
            mensagem: mensagemIA);

        handler.Enfileirar(HttpStatusCode.ServiceUnavailable, "{\"error\":\"overloaded\"}");
        handler.Enfileirar(HttpStatusCode.OK, EnveloparRespostaGemini(jsonIA));

        var resultado = await service.GerarAsync(produto);

        Assert.Equal(2, handler.QuantidadeChamadas);
        Assert.True(resultado.GeradaPorIA);
        Assert.False(resultado.PrecoAjustadoPeloPiso);
        Assert.Equal(85m, resultado.PrecoPromocional);
        Assert.Equal("Desconto direto", resultado.TipoPromocao);
        Assert.Equal(mensagemIA, resultado.Mensagem);
    }
}
