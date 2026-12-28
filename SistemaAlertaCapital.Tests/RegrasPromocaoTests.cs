using Microsoft.Extensions.Configuration;
using SistemaAlertaCapital.Models;
using SistemaAlertaCapital.Services;

namespace SistemaAlertaCapital.Tests;

public class RegrasPromocaoTests
{
    private static RegrasPromocao CriarRegras()
    {
        var configuracao = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Promocao:DescontoAte270Dias"] = "10",
                ["Promocao:DescontoAte365Dias"] = "20",
                ["Promocao:DescontoAcima365Dias"] = "30"
            })
            .Build();

        return new RegrasPromocao(configuracao);
    }

    [Theory]
    [InlineData(270, 10)]
    [InlineData(271, 20)]
    [InlineData(365, 20)]
    [InlineData(366, 30)]
    public void DescontoPadraoPercentual_PorFaixaDeDias_RetornaPercentualEsperado(
        int diasSemVenda,
        decimal descontoEsperado)
    {
        var regras = CriarRegras();

        var desconto = regras.DescontoPadraoPercentual(diasSemVenda);

        Assert.Equal(descontoEsperado, desconto);
    }

    [Fact]
    public void SugestaoPadrao_ComDescontoAbaixoDoCusto_AplicaPisoEMarcaAjustado()
    {
        var regras = CriarRegras();
        var produto = new Produto
        {
            IdProduto = 1,
            NomeProduto = "Produto Teste Piso",
            CustoUnitario = 90m,
            PrecoVenda = 100m,
            DiasSemVenda = 400,
            QuantidadeEstoque = 5
        };

        var sugestao = regras.SugestaoPadrao(produto);

        Assert.Equal(90m, sugestao.PrecoPromocional);
        Assert.True(sugestao.PrecoAjustadoPeloPiso);
        Assert.False(sugestao.GeradaPorIA);
    }

    [Fact]
    public void SugestaoPadrao_SemAtingirPiso_CalculaPrecoLucroEValorRecuperavel()
    {
        var regras = CriarRegras();
        var produto = new Produto
        {
            IdProduto = 2,
            NomeProduto = "Produto Teste Sem Piso",
            CustoUnitario = 489m,
            PrecoVenda = 689.90m,
            DiasSemVenda = 185,
            QuantidadeEstoque = 8
        };

        var sugestao = regras.SugestaoPadrao(produto);

        Assert.Equal(620.91m, sugestao.PrecoPromocional);
        Assert.Equal(131.91m, sugestao.LucroUnitario);
        Assert.Equal(4967.28m, sugestao.ValorRecuperavel);
        Assert.False(sugestao.PrecoAjustadoPeloPiso);
        Assert.False(sugestao.GeradaPorIA);
    }
}
