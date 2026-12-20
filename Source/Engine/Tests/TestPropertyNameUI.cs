// Copyright (c) Wojciech Figat. All rights reserved.

#if FLAX_TESTS
using FlaxEditor.Utilities;
using NUnit.Framework;

namespace FlaxEditor.Tests
{
    [TestFixture]
    public class TestPropertyNameUI
    {
        [Test]
        public void TestFormatting()
        {
            Assert.AreEqual("Property", EditorUtils.GetPropertyNameUI("property"));
            Assert.AreEqual("Property", EditorUtils.GetPropertyNameUI("_property"));
            Assert.AreEqual("Property", EditorUtils.GetPropertyNameUI("m_property"));
            Assert.AreEqual("Property", EditorUtils.GetPropertyNameUI("g_property"));
            Assert.AreEqual("Property", EditorUtils.GetPropertyNameUI("Property"));
            Assert.AreEqual("Property 1", EditorUtils.GetPropertyNameUI("Property1"));
            Assert.AreEqual("Property Name", EditorUtils.GetPropertyNameUI("PropertyName"));
            Assert.AreEqual("Property Name", EditorUtils.GetPropertyNameUI("Property_Name"));
            Assert.AreEqual("Property 123", EditorUtils.GetPropertyNameUI("Property_123"));
            Assert.AreEqual("Property TMP", EditorUtils.GetPropertyNameUI("Property_TMP"));
            Assert.AreEqual("Property TMP", EditorUtils.GetPropertyNameUI("PropertyTMP"));
            Assert.AreEqual("Property T", EditorUtils.GetPropertyNameUI("PropertyT"));
            Assert.AreEqual("Property TMP Word", EditorUtils.GetPropertyNameUI("PropertyTMPWord"));
            Assert.AreEqual("Generate SDF On Model Import", EditorUtils.GetPropertyNameUI("GenerateSDFOnModelImport"));
        }
    }
}
#endif
