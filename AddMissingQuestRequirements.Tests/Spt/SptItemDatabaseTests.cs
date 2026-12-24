using AddMissingQuestRequirements.Spt;
using FluentAssertions;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace AddMissingQuestRequirements.Tests.Spt;

public class SptItemDatabaseTests
{
    [Fact]
    public void Enum_props_keep_the_text_they_have_in_items_json()
    {
        var props = SptItemDatabase.SerializeProps(new TemplateItemProperties
        {
            ThrowType = ThrowWeapType.frag_grenade,
        });

        props["ThrowType"].ToString().Should().Be("frag_grenade");
    }
}
